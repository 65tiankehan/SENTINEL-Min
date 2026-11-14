using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace SentinelMin.Core
{
    public static class BotBundleLoadPolicy
    {
        public static T[] SelectCurrentProfileResources<T>(
            Func<bool, IEnumerable<T>> getPaths)
        {
            if (getPaths == null)
                throw new ArgumentNullException(nameof(getPaths));

            return getPaths(false)?.ToArray() ??
                Array.Empty<T>();
        }

        public static T[][] CreateNativeLoadPlan<T>(
            T[] resources)
        {
            if (resources == null)
                throw new ArgumentNullException(nameof(resources));

            if (resources.Length == 0)
                return Array.Empty<T[]>();

            var request = new T[resources.Length];
            Array.Copy(
                resources,
                0,
                request,
                0,
                resources.Length);
            return new[] { request };
        }

        public static T[] MergeUniqueResources<T>(
            IEnumerable<IEnumerable<T>> profileResources,
            Func<T, string> keySelector)
        {
            if (profileResources == null)
                throw new ArgumentNullException(nameof(profileResources));
            if (keySelector == null)
                throw new ArgumentNullException(nameof(keySelector));

            var seen = new HashSet<string>(
                StringComparer.OrdinalIgnoreCase);
            var merged = new List<T>();
            foreach (IEnumerable<T> resources in profileResources)
            {
                if (resources == null)
                    continue;

                foreach (T resource in resources)
                {
                    if (seen.Add(keySelector(resource)))
                        merged.Add(resource);
                }
            }

            return merged.ToArray();
        }

        public static T[] FilterSuccessfullyLoadedResources<T>(
            IEnumerable<T> resources,
            IEnumerable<string> successfulPaths,
            Func<T, string> keySelector)
        {
            if (resources == null)
                throw new ArgumentNullException(nameof(resources));
            if (successfulPaths == null)
                throw new ArgumentNullException(nameof(successfulPaths));
            if (keySelector == null)
                throw new ArgumentNullException(nameof(keySelector));

            var loaded = new HashSet<string>(
                successfulPaths.Where(
                    path =>
                        !string.IsNullOrEmpty(path)),
                StringComparer.OrdinalIgnoreCase);
            return resources
                .Where(
                    resource =>
                    {
                        string path =
                            keySelector(resource);
                        return string.IsNullOrEmpty(path) ||
                               !loaded.Contains(path);
                    })
                .ToArray();
        }

        public static CancellationToken SelectRaidCancellationToken(
            CancellationToken raidToken)
        {
            return raidToken;
        }
    }
}

