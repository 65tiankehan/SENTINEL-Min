#![cfg_attr(not(debug_assertions), windows_subsystem = "windows")]

use std::fs;
use std::io::{Cursor, Write};
use std::path::{Path, PathBuf};

use serde::{Deserialize, Serialize};
use tauri::Manager;

const PAYLOAD: &[u8] = include_bytes!("../payload/payload.zip");
const PRODUCT: &str = "SENTINEL MIN";
const VERSION: &str = env!("CARGO_PKG_VERSION");
const CLIENT_DIR: &str = "BepInEx/plugins/SENTINEL.Min";
const SERVER_DIR: &str = "SPT_Runtime/user/mods/SENTINEL.Min.Server";
const CONFIG_FILE: &str = "BepInEx/config/SENTINEL-Min.json";

#[derive(Serialize, Clone, Default)]
pub struct Detection {
    pub root: String,
    pub has_game: bool,
    pub has_bepinex: bool,
    pub has_server_root: bool,
    pub has_bigbrain: bool,
    pub installed: bool,
    pub message: String,
}

#[derive(Serialize, Clone, Default)]
pub struct Report {
    pub ok: bool,
    pub files: Vec<String>,
    pub bytes: u64,
    pub message: String,
}

/// 跨次启动要记住的两件事：引导看过没有、上次装到哪个目录。
#[derive(Serialize, Deserialize, Clone, Default)]
pub struct AppState {
    #[serde(default)]
    pub intro_seen: bool,
    #[serde(default)]
    pub last_root: String,
}

/// 安装器支持的三语。前端会把当前语言带进每个命令，
/// 这样返回给界面的 message（"环境正常"、"已卸载" 这类）不会前后不一致。
#[derive(Copy, Clone, PartialEq, Eq)]
pub enum Lang {
    Zh,
    En,
    Ru,
}

fn lang_of(value: &Option<String>) -> Lang {
    match value.as_deref().unwrap_or("").to_ascii_lowercase().as_str() {
        "zh" | "zh-cn" | "zh-hans" | "zh-sg" => Lang::Zh,
        "ru" | "ru-ru" => Lang::Ru,
        _ => Lang::En,
    }
}

fn t(lang: Lang, zh: &str, en: &str, ru: &str) -> String {
    match lang {
        Lang::Zh => zh.to_string(),
        Lang::En => en.to_string(),
        Lang::Ru => ru.to_string(),
    }
}

/// 读系统界面语言（Windows 注册表 `LocaleName`，形如 `zh-CN` / `ru-RU`）。
/// 前端自动选语言时优先问这里，比 WebView2 的 `navigator.language` 可靠：
/// 后者会被浏览器的「语言偏好列表」影响，注册表只反映真正的系统语言。
fn system_locale() -> String {
    #[cfg(windows)]
    {
        use winreg::enums::HKEY_CURRENT_USER;
        use winreg::RegKey;
        if let Ok(key) = RegKey::predef(HKEY_CURRENT_USER).open_subkey(r"Control Panel\International") {
            if let Ok(name) = key.get_value::<String, _>("LocaleName") {
                let name = name.trim().to_string();
                if !name.is_empty() {
                    return name;
                }
            }
        }
    }
    std::env::var("LANG").unwrap_or_default()
}

fn state_file() -> PathBuf {
    let base = std::env::var("LOCALAPPDATA")
        .ok()
        .filter(|value| !value.trim().is_empty())
        .map(PathBuf::from)
        .unwrap_or_else(|| std::env::temp_dir());
    base.join("SENTINEL-MIN").join("state.json")
}

fn read_state() -> AppState {
    match fs::read_to_string(state_file()) {
        Ok(text) => serde_json::from_str::<AppState>(&text).unwrap_or_default(),
        Err(_) => AppState::default(),
    }
}

fn persist_state(state: &AppState) {
    let path = state_file();
    if let Some(parent) = path.parent() {
        let _ = fs::create_dir_all(parent);
    }
    if let Ok(text) = serde_json::to_string_pretty(state) {
        let _ = fs::write(path, text);
    }
}

fn normalize_root(input: &str) -> PathBuf {
    let trimmed = input.trim().trim_matches('"');
    PathBuf::from(trimmed)
}

/// BigBrain 的放置方式有好几种（子目录、平铺 dll、目录名带版本号），
/// 只要 `plugins` 往下几层能翻到 `DrakiaXYZ-BigBrain.dll` 就算有。
/// 运行期我们是按程序集名找的，所以这里也必须宽松，否则会出现
/// 「装好了 BigBrain、安装器却提示没检测到」的误报。
///
/// 2026-11-22 修：原实现用 `depth_left` 计数，但它是**每弹出一个目录就减一**，
/// 不是每下一层减一 —— plugins 下一共有 4 个子目录时，第 3 个之后全部 `continue`，
/// 于是 `DrakiaXYZ-BigBrain` 根本没被翻开，用户装好了也报「未检测到」。
/// 现在改成显式的 (目录, 层深) 队列，层深按父目录 +1。
fn has_bigbrain_anywhere(root: &Path) -> bool {
    const MAX_DEPTH: u32 = 4;
    const MAX_DIRS: usize = 4096;

    let plugins = root.join("BepInEx/plugins");
    if !plugins.is_dir() {
        return false;
    }

    let mut stack: Vec<(PathBuf, u32)> = vec![(plugins, 0)];
    let mut visited = 0usize;

    while let Some((dir, depth)) = stack.pop() {
        if depth > MAX_DEPTH || visited >= MAX_DIRS {
            continue;
        }
        visited += 1;

        let Ok(entries) = fs::read_dir(&dir) else { continue };
        for entry in entries.flatten() {
            let path = entry.path();
            if path.is_file() {
                if path
                    .file_name()
                    .and_then(|n| n.to_str())
                    .map(|n| n.eq_ignore_ascii_case("DrakiaXYZ-BigBrain.dll"))
                    .unwrap_or(false)
                {
                    return true;
                }
            } else if path.is_dir() {
                stack.push((path, depth + 1));
            }
        }
    }
    false
}

fn check(root: &Path, lang: Lang) -> Detection {
    let has_game = root.join("EscapeFromTarkov.exe").is_file();
    let has_bepinex = root.join("BepInEx").is_dir();
    let has_server_root = root.join("SPT_Runtime/user/mods").is_dir() || root.join("user/mods").is_dir();
    let has_bigbrain = has_bigbrain_anywhere(root);
    let installed = root.join(CLIENT_DIR).join("SENTINEL.Min.dll").is_file();

    let mut missing = Vec::new();
    if !has_game {
        missing.push(t(
            lang,
            "找不到 EscapeFromTarkov.exe",
            "EscapeFromTarkov.exe not found",
            "EscapeFromTarkov.exe не найден",
        ));
    }
    if !has_bepinex {
        missing.push(t(lang, "找不到 BepInEx", "BepInEx not found", "BepInEx не найден"));
    }
    if !has_server_root {
        missing.push(t(
            lang,
            "找不到 SPT_Runtime/user/mods",
            "SPT_Runtime/user/mods not found",
            "SPT_Runtime/user/mods не найден",
        ));
    }
    if !has_bigbrain {
        missing.push(t(
            lang,
            "未检测到 BigBrain（保镖能生成但不会动）",
            "BigBrain not detected (bodyguards spawn but never move)",
            "BigBrain не найден (телохранители появятся, но не сдвинутся)",
        ));
    }

    Detection {
        root: root.to_string_lossy().to_string(),
        has_game,
        has_bepinex,
        has_server_root,
        has_bigbrain,
        installed,
        message: if missing.is_empty() {
            t(lang, "环境正常", "All checks passed", "Всё в порядке")
        } else {
            missing.join(if lang == Lang::Zh { "；" } else { "; " })
        },
    }
}


fn extract_to(root: &Path, lang: Lang) -> Result<(Vec<String>, u64), String> {
    let corrupt = |e: String| {
        t(
            lang,
            &format!("载荷损坏：{e}"),
            &format!("Payload is corrupt: {e}"),
            &format!("Архив повреждён: {e}"),
        )
    };
    let mut archive = zip::ZipArchive::new(Cursor::new(PAYLOAD)).map_err(|e| corrupt(e.to_string()))?;
    let mut files = Vec::new();
    let mut bytes = 0u64;

    for index in 0..archive.len() {
        let mut entry = archive
            .by_index(index)
            .map_err(|e| corrupt(e.to_string()))?;
        let name = entry.name().replace('\\', "/");
        if name.contains("..") {
            continue;
        }
        if name.ends_with('/') {
            continue;
        }

        // 服务端模组目录可能在 SPT_Runtime/user/mods 或 user/mods 两处，按实际存在的那条落盘。
        let relative = if name.starts_with("SPT_Runtime/") && !root.join("SPT_Runtime/user/mods").is_dir() {
            name.trim_start_matches("SPT_Runtime/").to_string()
        } else {
            name.clone()
        };

        let target = root.join(relative.replace('/', std::path::MAIN_SEPARATOR_STR));
        if let Some(parent) = target.parent() {
            fs::create_dir_all(parent).map_err(|e| {
                t(
                    lang,
                    &format!("建目录失败 {}：{e}", parent.display()),
                    &format!("Cannot create {}: {e}", parent.display()),
                    &format!("Не удалось создать {}: {e}", parent.display()),
                )
            })?;
        }

        let mut buffer = Vec::new();
        std::io::copy(&mut entry, &mut buffer).map_err(|e| {
            t(
                lang,
                &format!("解压失败 {name}：{e}"),
                &format!("Cannot extract {name}: {e}"),
                &format!("Не удалось распаковать {name}: {e}"),
            )
        })?;
        let write_error = |e: std::io::Error| {
            t(
                lang,
                &format!("写入失败 {}：{e}", target.display()),
                &format!("Cannot write {}: {e}", target.display()),
                &format!("Не удалось записать {}: {e}", target.display()),
            )
        };
        let mut file = fs::File::create(&target).map_err(write_error)?;
        file.write_all(&buffer).map_err(write_error)?;

        bytes += buffer.len() as u64;
        files.push(relative);
    }

    Ok((files, bytes))
}

#[tauri::command]
fn detect_path(root: String, lang: Option<String>) -> Detection {
    check(&normalize_root(&root), lang_of(&lang))
}

/// 前端启动时问一次系统语言，用来决定界面用中文、英文还是俄语。
#[tauri::command]
fn system_lang() -> String {
    system_locale()
}

#[tauri::command]
fn load_state() -> AppState {
    read_state()
}

#[tauri::command]
fn save_state(intro_seen: bool, last_root: String) -> bool {
    let mut state = read_state();
    state.intro_seen = intro_seen;
    if !last_root.trim().is_empty() {
        state.last_root = last_root;
    }
    persist_state(&state);
    true
}

#[tauri::command]
fn install(root: String, lang: Option<String>) -> Report {
    let lang = lang_of(&lang);
    let base = normalize_root(&root);
    if !base.join("BepInEx").is_dir() {
        return Report {
            ok: false,
            message: t(
                lang,
                "这个目录里没有 BepInEx，先确认选的是游戏根目录。",
                "There is no BepInEx folder here — make sure this is the game root.",
                "В этой папке нет BepInEx — проверь, что это корень игры.",
            ),
            ..Default::default()
        };
    }

    match extract_to(&base, lang) {
        Ok((files, bytes)) => {
            write_uninstall_entry(&base);
            let mut state = read_state();
            state.intro_seen = true;
            state.last_root = base.to_string_lossy().to_string();
            persist_state(&state);
            Report {
                ok: true,
                files,
                bytes,
                message: t(
                    lang,
                    &format!("已安装，共 {} KB", bytes / 1024),
                    &format!("Installed, {} KB total", bytes / 1024),
                    &format!("Установлено, всего {} КБ", bytes / 1024),
                ),
            }
        }
        Err(error) => Report {
            ok: false,
            message: error,
            ..Default::default()
        },
    }
}

#[tauri::command]
fn uninstall(root: String, keep_config: bool, lang: Option<String>) -> Report {
    let lang = lang_of(&lang);
    let base = normalize_root(&root);
    let mut removed = Vec::new();

    for dir in [CLIENT_DIR, SERVER_DIR] {
        let path = base.join(dir.replace('/', std::path::MAIN_SEPARATOR_STR));
        if path.exists() {
            let _ = fs::remove_dir_all(&path);
            removed.push(dir.to_string());
        }
    }
    let legacy = base.join("user/mods/SENTINEL.Min.Server");
    if legacy.exists() {
        let _ = fs::remove_dir_all(&legacy);
        removed.push("user/mods/SENTINEL.Min.Server".to_string());
    }

    if !keep_config {
        let config = base.join(CONFIG_FILE.replace('/', std::path::MAIN_SEPARATOR_STR));
        if config.is_file() {
            let _ = fs::remove_file(&config);
            removed.push(CONFIG_FILE.to_string());
        }
    }

    remove_uninstall_entry();

    Report {
        ok: true,
        files: removed,
        bytes: 0,
        message: if keep_config {
            t(
                lang,
                "已卸载，设置文件保留",
                "Uninstalled — your settings file was kept",
                "Удалено — файл настроек сохранён",
            )
        } else {
            t(
                lang,
                "已卸载，设置一并删除",
                "Uninstalled — settings removed as well",
                "Удалено вместе с настройками",
            )
        },
    }
}

#[tauri::command]
fn open_path(path: String) {
    let target = normalize_root(&path);
    if target.exists() {
        let _ = std::process::Command::new("explorer").arg(target).spawn();
    }
}

/// 打开官方 KOOK 频道（安装器里的「加入社区」入口）。
/// 只放行白名单前缀，安装器不能被当成通用浏览器；同时拒绝空格与引号，免得拼进 cmd 时被拆参数。
#[tauri::command]
fn open_url(url: String) {
    const ALLOWED: [&str; 2] = ["https://kook.vip/", "https://sentinelspt.top/"];
    if !ALLOWED.iter().any(|p| url.starts_with(p)) || url.contains(' ') || url.contains('"') {
        return;
    }

    #[cfg(windows)]
    {
        // start 的第一个空参数是窗口标题占位，缺了会把 URL 当标题、什么都不打开
        let _ = std::process::Command::new("cmd")
            .args(["/C", "start", "", &url])
            .spawn();
    }
    #[cfg(not(windows))]
    {
        let _ = std::process::Command::new("xdg-open").arg(&url).spawn();
    }
}

#[tauri::command]
fn close_window(window: tauri::Window) {
    let _ = window.close();
}

#[tauri::command]
fn product_info() -> serde_json::Value {
    serde_json::json!({
        "name": PRODUCT,
        "version": VERSION,
        "client": CLIENT_DIR,
        "server": SERVER_DIR,
        "config": CONFIG_FILE,
        "payloadBytes": PAYLOAD.len(),
    })
}

#[cfg(windows)]
fn write_uninstall_entry(root: &Path) {
    use winreg::enums::HKEY_CURRENT_USER;
    use winreg::RegKey;

    let exe = std::env::current_exe().unwrap_or_default();
    let hkcu = RegKey::predef(HKEY_CURRENT_USER);
    if let Ok(key) = hkcu.create_subkey(r"Software\Microsoft\Windows\CurrentVersion\Uninstall\SENTINEL MIN") {
        let key = key.0;
        let _ = key.set_value("DisplayName", &PRODUCT);
        let _ = key.set_value("DisplayVersion", &VERSION);
        let _ = key.set_value("Publisher", &"passionYang");
        let _ = key.set_value("InstallLocation", &root.to_string_lossy().to_string());
        let _ = key.set_value("UninstallString", &format!("\"{}\" --uninstall", exe.to_string_lossy()));
        let _ = key.set_value("NoModify", &1u32);
        let _ = key.set_value("NoRepair", &1u32);
    }
}

#[cfg(not(windows))]
fn write_uninstall_entry(_root: &Path) {}

#[cfg(windows)]
fn remove_uninstall_entry() {
    use winreg::enums::HKEY_CURRENT_USER;
    use winreg::RegKey;

    let hkcu = RegKey::predef(HKEY_CURRENT_USER);
    let _ = hkcu.delete_subkey_all(r"Software\Microsoft\Windows\CurrentVersion\Uninstall\SENTINEL MIN");
}

#[cfg(not(windows))]
fn remove_uninstall_entry() {}

fn main() {
    tauri::Builder::default()
        .plugin(tauri_plugin_dialog::init())
        .invoke_handler(tauri::generate_handler![
            detect_path,
            system_lang,
            load_state,
            save_state,
            install,
            uninstall,
            open_path,
            open_url,
            close_window,
            product_info
        ])
        .setup(|app| {
            // WebView2 会跟随系统「放大文字/缩放」把页面按 1.25 渲染，窗口却是 1:1 物理像素，
            // 结果内容比窗口大、右下角按钮被裁掉。强制 1.0 让设计稿的像素等于窗口像素。
            apply_window_rounding(app.handle());
            if let Some(window) = app.get_webview_window("main") {
                let _ = window.set_zoom(1.0);
                // 窗口按「逻辑像素」再定一次尺寸，避免 125% 缩放下窗口是 520 物理像素、
                // 而 WebView2 按 416 CSS 像素排版，导致右侧按钮被裁。
                let _ = window.set_size(tauri::LogicalSize::new(520.0, 448.0));
            }
            if std::env::args().any(|arg| arg == "--uninstall") {
                if let Some(window) = app.get_webview_window("main") {
                    let _ = window.eval("window.__START_UNINSTALL__ = true;");
                }
            }
            Ok(())
        })
        .run(tauri::generate_context!())
        .expect("SENTINEL MIN 安装器启动失败");
}

/// 无边框透明窗请求 DWM 圆角（Win11 一致）：WebView2 在本机不合成透明，
/// 靠窗口区域的圆角裁切才能得到真正的圆角，而不是四角方形。
#[cfg(windows)]
fn apply_window_rounding(app: &tauri::AppHandle) {
    use tauri::Manager;
    if let Some(w) = app.get_webview_window("main") {
        if let Ok(hwnd) = w.hwnd() {
            use windows_sys::Win32::Graphics::Dwm::{
                DwmSetWindowAttribute, DWMWA_WINDOW_CORNER_PREFERENCE, DWMWCP_ROUND,
            };
            let pref = DWMWCP_ROUND as u32;
            unsafe {
                // Win11 才认；Win10 返回错误码，下面用窗口区域兜底
                DwmSetWindowAttribute(
                    hwnd.0,
                    DWMWA_WINDOW_CORNER_PREFERENCE as u32,
                    &pref as *const u32 as *const core::ffi::c_void,
                    4,
                );

                // Win10（本机 19045）DWM 不支持圆角，改用窗口区域裁切。
                use windows_sys::Win32::Foundation::RECT;
                use windows_sys::Win32::Graphics::Gdi::{CreateRoundRectRgn, SetWindowRgn};
                use windows_sys::Win32::UI::WindowsAndMessaging::GetWindowRect;

                let mut rect: RECT = core::mem::zeroed();
                if GetWindowRect(hwnd.0, &mut rect) != 0 {
                    let width = rect.right - rect.left;
                    let height = rect.bottom - rect.top;
                    // 18 逻辑像素，按 520 宽等比换算到实际像素（125% 缩放时约 22px）
                    let radius = (18.0f32 * (width as f32 / 520.0)).round() as i32;
                    let rgn = CreateRoundRectRgn(0, 0, width + 1, height + 1, radius, radius);
                    if !rgn.is_null() {
                        SetWindowRgn(hwnd.0, rgn, 1);
                    }
                }
            }
        }
    }
}

#[cfg(not(windows))]
fn apply_window_rounding(_app: &tauri::AppHandle) {}
#[cfg(test)]
mod tests {
    use super::*;

    /// 真机回归：这个目录是用户现场（BigBrain 装在 plugins\DrakiaXYZ-BigBrain\ 下），
    /// 上一版正因为目录计数写错而报「未检测到」。目录不存在时不判失败，换个机器也能跑。
    #[test]
    fn detects_bigbrain_in_real_spt_tree() {
        let root = Path::new(r"E:\EFT");
        if !root.join("BepInEx/plugins").is_dir() {
            return;
        }
        assert!(
            has_bigbrain_anywhere(root),
            "有 BepInEx/plugins 却翻不到 DrakiaXYZ-BigBrain.dll，说明遍历仍有缺陷"
        );
    }

    /// 空目录 / 没有 BigBrain 的树必须返回 false，别把「什么都没装」也放过。
    #[test]
    fn missing_bigbrain_is_false() {
        let base = std::env::temp_dir().join("sentinel-min-detect-test");
        let plugins = base.join("BepInEx/plugins/SomeMod");
        fs::create_dir_all(&plugins).unwrap();
        assert!(!has_bigbrain_anywhere(&base));
        let _ = fs::remove_dir_all(&base);
    }

    /// 语言判定：前端传的是 language tag，各种写法都要落到同一种；
    /// 空值/未知值一律给英文，绝不能让界面停在无字状态。
    #[test]
    fn maps_language_tags() {
        for tag in ["zh", "zh-CN", "zh-Hans", "ZH-cn"] {
            assert!(lang_of(&Some(tag.to_string())) == Lang::Zh, "{tag} 应判为中文");
        }
        for tag in ["ru", "ru-RU", "RU"] {
            assert!(lang_of(&Some(tag.to_string())) == Lang::Ru, "{tag} 应判为俄语");
        }
        for tag in ["", "en", "en-US", "de-DE"] {
            assert!(lang_of(&Some(tag.to_string())) == Lang::En, "{tag} 应回落英文");
        }
        assert!(lang_of(&None) == Lang::En);
    }

    /// 三语表不能有漏翻：拿一条最长的俄语串验证 t() 真的按语言分支。
    #[test]
    fn translates_by_language() {
        assert_eq!(t(Lang::Zh, "环境正常", "ok", "ok"), "环境正常");
        assert_eq!(t(Lang::En, "环境正常", "All checks passed", "ok"), "All checks passed");
        assert_eq!(t(Lang::Ru, "环境正常", "ok", "Всё в порядке"), "Всё в порядке");
    }
}