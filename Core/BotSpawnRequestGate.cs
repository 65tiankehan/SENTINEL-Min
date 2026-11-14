using System.Threading;

namespace SentinelMin.Core
{
    public sealed class BotSpawnRequestGate
    {
        private int _active;

        public bool IsActive =>
            Volatile.Read(ref _active) != 0;

        public bool TryEnter()
        {
            return Interlocked.CompareExchange(
                ref _active,
                1,
                0) == 0;
        }

        public void Exit()
        {
            Interlocked.Exchange(
                ref _active,
                0);
        }
    }
}

