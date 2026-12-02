using System;
using FishNet.Broadcast;

namespace GAUNTLET.Networking
{
    /// <summary>Why a player is out of the round.</summary>
    public enum EliminationReason : byte
    {
        None = 0,
        /// <summary>Their last stock was lost to a ring-out.</summary>
        OutOfStocks = 1,
        /// <summary>They left (or were kicked, or dropped) while still in the round.</summary>
        Disconnected = 2,
    }

    /// <summary>What a ring-out did to the player's stocks (<see cref="StockLedger.RingOut"/>).</summary>
    public enum RingOutResult : byte
    {
        /// <summary>Not counted: no round running, or the player was not in it (eliminated, spectating).</summary>
        NotCounted = 0,
        /// <summary>One stock lost, some left: the player respawns.</summary>
        LostStock = 1,
        /// <summary>The last stock lost: the player is out and does not respawn.</summary>
        Eliminated = 2,
    }

    /// <summary>One player's standing in the current round. Server owned, sent to everyone.</summary>
    [Serializable]
    public struct MatchPlayer
    {
        public int clientId;
        /// <summary><see cref="LobbyRules.NoTeam"/> in a free-for-all.</summary>
        public int team;
        /// <summary>Stocks left, the current one included. Zero once eliminated.</summary>
        public int stocks;
        /// <summary>Was in the round and is out of it now (<see cref="reason"/> says why).</summary>
        public bool eliminated;
        public EliminationReason reason;
        /// <summary>1 for the first player out of the round, 2 for the next; 0 while in it.</summary>
        public int eliminationOrder;
        /// <summary>
        /// Joined after the round had begun (someone had already lost a stock): has no character
        /// and watches until the next reset. Never counted as alive or as eliminated.
        /// </summary>
        public bool spectator;

        /// <summary>In the round with a stock left: has, or is about to get, a character.</summary>
        public bool Alive => !eliminated && !spectator && stocks > 0;
    }

    /// <summary>Server to everyone: the whole round's stock state, sent whenever any of it changes.</summary>
    public struct MatchStateBroadcast : IBroadcast
    {
        /// <summary>A round with stocks is running (a match, not the hub or a scene load).</summary>
        public bool active;
        public int startingStocks;
        /// <summary>Nobody has lost a stock yet: someone joining now gets a full set and plays.</summary>
        public bool joinOpen;
        public MatchPlayer[] players;
    }

    /// <summary>
    /// Server to everyone: where the match's round flow is (<see cref="RoundController"/>), sent
    /// on every change and to each joiner. Times are server ticks, so every screen counts down to
    /// the same tick (compare with the server tick as the client estimates it).
    /// </summary>
    public struct RoundStateBroadcast : IBroadcast
    {
        public RoundPhase phase;
        /// <summary>The round being played or last played, from 1. 0 outside a match.</summary>
        public int round;
        public int roundsPlayed;
        public uint phaseStartTick;
        /// <summary>Tick the countdown, round-over pause or results end on; 0 for an untimed phase.</summary>
        public uint phaseEndTick;
        /// <summary>The round is contested: two or more sides were present as the fight started.</summary>
        public bool contested;
        public RoundOutcome lastOutcome;
        /// <summary>Side that won the last round, or <see cref="RoundLedger.NoSide"/>.</summary>
        public int lastWinner;
        /// <summary>Sides that went out together in the last drawn round.</summary>
        public int[] lastTied;
        /// <summary>Side that won the match, or <see cref="RoundLedger.NoSide"/>.</summary>
        public int matchWinner;
        /// <summary>Sides are teams (team indices); otherwise they are client ids.</summary>
        public bool teams;
        public RoundScore[] scores;
        public RoundSettings settings;
    }
}
