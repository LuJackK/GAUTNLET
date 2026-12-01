using System.Collections.Generic;

namespace GAUNTLET.Networking
{
    /// <summary>
    /// Stocks for one round: who is in it, how many stocks each has left, who is out and in which
    /// order, and who is only watching. Pure logic with no Unity or FishNet in it, so it is tested
    /// on its own (<c>StockTests</c>). <see cref="MatchState"/> holds the server's copy and sends
    /// it to everyone; a client's copy is whatever the server last sent.
    ///
    /// The rules:
    /// <list type="bullet">
    /// <item><see cref="Reset"/> starts a round with nobody in it; <see cref="Join"/> adds players.</item>
    /// <item>A player who joins while <see cref="JoinOpen"/> (nobody has lost a stock since the
    /// reset) gets the full set of stocks and plays. One who joins after that is a spectator until
    /// the next reset.</item>
    /// <item>Every ring-out costs a stock (<see cref="RingOut"/>). The last one eliminates.</item>
    /// <item>Leaving while still in the round eliminates (<see cref="Disconnect"/>). A spectator
    /// who leaves is simply removed; an eliminated player's record stays.</item>
    /// </list>
    /// </summary>
    public sealed class StockLedger
    {
        public const int DefaultStartingStocks = 3;
        public const int MaxStartingStocks = 99;

        private readonly List<MatchPlayer> _players = new List<MatchPlayer>();
        private int _eliminations;

        public IReadOnlyList<MatchPlayer> Players => _players;
        public int StartingStocks { get; private set; } = DefaultStartingStocks;
        /// <summary>Nobody has lost a stock since the last reset: joiners still get to play.</summary>
        public bool JoinOpen { get; private set; } = true;

        public static int ClampStocks(int stocks) => stocks < 1 ? 1 : stocks > MaxStartingStocks ? MaxStartingStocks : stocks;

        /// <summary>Starts a new round: nobody in it, joining open, everyone who joins gets <paramref name="startingStocks"/>.</summary>
        public void Reset(int startingStocks)
        {
            _players.Clear();
            _eliminations = 0;
            StartingStocks = ClampStocks(startingStocks);
            JoinOpen = true;
        }

        /// <summary>
        /// Adds a player to the round: with full stocks while joining is open, as a spectator
        /// after. A player already in the ledger is returned unchanged.
        /// </summary>
        public MatchPlayer Join(int clientId, int team)
        {
            int index = IndexOf(clientId);
            if (index >= 0)
                return _players[index];

            var player = new MatchPlayer
            {
                clientId = clientId,
                team = team,
                stocks = JoinOpen ? StartingStocks : 0,
                spectator = !JoinOpen,
            };
            _players.Add(player);
            return player;
        }

        /// <summary>
        /// A player left the blast zone. Costs one stock if they are alive; the last stock
        /// eliminates them. Closes joining for the rest of the round. A player not in the ledger
        /// joins first (so the ring-out counts against their full set while joining is open).
        /// </summary>
        public RingOutResult RingOut(int clientId, int team = LobbyRules.NoTeam)
        {
            Join(clientId, team);
            int index = IndexOf(clientId);
            MatchPlayer player = _players[index];
            if (!player.Alive)
                return RingOutResult.NotCounted;

            JoinOpen = false;
            player.stocks--;
            RingOutResult result = RingOutResult.LostStock;
            if (player.stocks <= 0)
            {
                player.stocks = 0;
                Eliminate(ref player, EliminationReason.OutOfStocks);
                result = RingOutResult.Eliminated;
            }
            _players[index] = player;
            return result;
        }

        /// <summary>
        /// A player's connection ended. True when that eliminated them (they were alive). A
        /// spectator is removed from the ledger; an eliminated player's record is kept.
        /// </summary>
        public bool Disconnect(int clientId)
        {
            int index = IndexOf(clientId);
            if (index < 0)
                return false;

            MatchPlayer player = _players[index];
            if (player.spectator)
            {
                _players.RemoveAt(index);
                return false;
            }
            if (!player.Alive)
                return false;

            player.stocks = 0;
            Eliminate(ref player, EliminationReason.Disconnected);
            _players[index] = player;
            return true;
        }

        private void Eliminate(ref MatchPlayer player, EliminationReason reason)
        {
            player.eliminated = true;
            player.reason = reason;
            player.eliminationOrder = ++_eliminations;
        }

        /// <summary>Follows a team change from the lobby. True when it changed anything.</summary>
        public bool SetTeam(int clientId, int team)
        {
            int index = IndexOf(clientId);
            if (index < 0 || _players[index].team == team)
                return false;
            MatchPlayer player = _players[index];
            player.team = team;
            _players[index] = player;
            return true;
        }

        public bool TryGet(int clientId, out MatchPlayer player)
        {
            int index = IndexOf(clientId);
            player = index >= 0 ? _players[index] : default;
            return index >= 0;
        }

        public bool IsAlive(int clientId) => TryGet(clientId, out MatchPlayer player) && player.Alive;

        public int AliveCount
        {
            get
            {
                int count = 0;
                for (int i = 0; i < _players.Count; i++)
                    if (_players[i].Alive)
                        count++;
                return count;
            }
        }

        /// <summary>Fills <paramref name="clientIds"/> with every player still in the round.</summary>
        public void GetAlivePlayers(List<int> clientIds)
        {
            clientIds.Clear();
            for (int i = 0; i < _players.Count; i++)
                if (_players[i].Alive)
                    clientIds.Add(_players[i].clientId);
        }

        /// <summary>
        /// Fills <paramref name="teams"/> with every team that has a player still in the round,
        /// in ascending order. Players without a team (a free-for-all) are not counted.
        /// </summary>
        public void GetAliveTeams(List<int> teams)
        {
            teams.Clear();
            for (int i = 0; i < _players.Count; i++)
            {
                int team = _players[i].team;
                if (_players[i].Alive && team >= 0 && !teams.Contains(team))
                    teams.Add(team);
            }
            teams.Sort();
        }

        /// <summary>Client side: takes the server's state as it is.</summary>
        public void Replace(int startingStocks, bool joinOpen, MatchPlayer[] players)
        {
            _players.Clear();
            _eliminations = 0;
            StartingStocks = ClampStocks(startingStocks);
            JoinOpen = joinOpen;
            if (players == null)
                return;
            _players.AddRange(players);
            for (int i = 0; i < players.Length; i++)
                if (players[i].eliminationOrder > _eliminations)
                    _eliminations = players[i].eliminationOrder;
        }

        public MatchPlayer[] ToArray() => _players.ToArray();

        private int IndexOf(int clientId)
        {
            for (int i = 0; i < _players.Count; i++)
                if (_players[i].clientId == clientId)
                    return i;
            return -1;
        }
    }
}
