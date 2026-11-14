using System;
using System.Threading;

namespace SentinelMin.Core
{
    public static class PoolResourceLoadGate
    {
        private static int _active;
        private static string _activeOwner;

        public static bool IsActive =>
            Volatile.Read(ref _active) != 0;

        public static string ActiveOwner =>
            Volatile.Read(ref _activeOwner) ??
            string.Empty;

        public static bool TryEnter(
            string owner,
            out IDisposable lease)
        {
            if (string.IsNullOrWhiteSpace(owner))
                throw new ArgumentException(
                    "A resource-load owner is required.",
                    nameof(owner));

            if (Interlocked.CompareExchange(
                    ref _active,
                    1,
                    0) != 0)
            {
                lease = null;
                return false;
            }

            Volatile.Write(ref _activeOwner, owner);
            lease = new GateLease();
            return true;
        }

        private static void Exit()
        {
            Volatile.Write(ref _activeOwner, null);
            Interlocked.Exchange(ref _active, 0);
        }

        private sealed class GateLease : IDisposable
        {
            private int _disposed;

            public void Dispose()
            {
                if (Interlocked.Exchange(
                        ref _disposed,
                        1) == 0)
                {
                    Exit();
                }
            }
        }
    }
}

