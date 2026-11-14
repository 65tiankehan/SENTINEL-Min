using System;
using System.Threading;

namespace SentinelMin.Core
{
    public sealed class SpawnActivationContext
    {
        public SpawnActivationContext(
            object botSpawner,
            object botsData,
            object localPlayer,
            bool asAlly,
            bool shouldInitializeGroup)
        {
            BotSpawner = botSpawner ??
                throw new ArgumentNullException(nameof(botSpawner));
            BotsData = botsData ??
                throw new ArgumentNullException(nameof(botsData));
            LocalPlayer = localPlayer ??
                throw new ArgumentNullException(nameof(localPlayer));
            AsAlly = asAlly;
            ShouldInitializeGroup = shouldInitializeGroup;
        }

        public object BotSpawner { get; }
        public object BotsData { get; }
        public object LocalPlayer { get; }
        public bool AsAlly { get; }
        public bool ShouldInitializeGroup { get; }

        public bool WorldEntryConfirmed =>
            Volatile.Read(ref _worldEntryConfirmed) != 0;

        public bool WorldRegistrationCompleted =>
            Volatile.Read(ref _worldRegistrationCompleted) != 0;

        public object ActivatedOwner { get; private set; }

        public bool TryConfirmWorldEntry(object owner)
        {
            if (owner == null)
                throw new ArgumentNullException(nameof(owner));

            if (Interlocked.CompareExchange(
                    ref _worldEntryConfirmed,
                    1,
                    0) != 0)
            {
                return false;
            }

            ActivatedOwner = owner;
            return true;
        }

        public void MarkWorldRegistrationComplete()
        {
            if (!WorldEntryConfirmed)
            {
                throw new InvalidOperationException(
                    "world_entry_not_confirmed");
            }

            Interlocked.Exchange(
                ref _worldRegistrationCompleted,
                1);
        }

        private int _worldEntryConfirmed;
        private int _worldRegistrationCompleted;
    }
}

