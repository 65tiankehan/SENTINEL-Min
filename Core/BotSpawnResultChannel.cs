using System;
using System.Collections.Concurrent;

namespace SentinelMin.Core
{
    public sealed class BotSpawnResult
    {
        public BotSpawnResult(
            string role,
            bool asAlly,
            int count,
            bool succeeded,
            string message)
        {
            Role = role ?? string.Empty;
            AsAlly = asAlly;
            Count = count;
            Succeeded = succeeded;
            Message = message ?? string.Empty;
        }

        public string Role { get; }
        public bool AsAlly { get; }
        public int Count { get; }
        public bool Succeeded { get; }
        public string Message { get; }
    }

    public sealed class BotSpawnResultChannel
    {
        private readonly ConcurrentQueue<BotSpawnResult> _results =
            new ConcurrentQueue<BotSpawnResult>();

        public void Publish(BotSpawnResult result)
        {
            if (result == null)
                throw new ArgumentNullException(nameof(result));

            _results.Enqueue(result);
        }

        public bool TryConsume(out BotSpawnResult result)
        {
            return _results.TryDequeue(out result);
        }
    }
}

