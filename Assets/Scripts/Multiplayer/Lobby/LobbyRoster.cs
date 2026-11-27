using System.Collections.Generic;

namespace GAUNTLET.Networking
{
    /// <summary>
    /// Who is in the session, which slot each holds and which team each is on. No networking in
    /// here: the server changes it through <see cref="Lobby"/>, and clients replace theirs with
    /// what the server sends.
    /// </summary>
    public sealed class LobbyRoster
    {
        private readonly List<LobbyPlayer> _players = new List<LobbyPlayer>();
        private int _nextJoinOrder;

        public IReadOnlyList<LobbyPlayer> Players => _players;
        public int Count => _players.Count;

        public bool TryGet(int clientId, out LobbyPlayer player)
        {
            int index = IndexOf(clientId);
            player = index >= 0 ? _players[index] : default;
            return index >= 0;
        }

        /// <summary>
        /// Adds a player on the lowest free slot and, with teams on, on the team that has the
        /// fewest players. A player already in the roster is returned as they are.
        /// </summary>
        public LobbyPlayer Add(int clientId, string name, bool isHost, int teamCount)
        {
            if (TryGet(clientId, out LobbyPlayer existing))
                return existing;

            int slot = LowestFreeSlot();
            var player = new LobbyPlayer
            {
                clientId = clientId,
                slot = slot,
                name = LobbyRules.CleanName(name, $"Player {slot + 1}"),
                isHost = isHost,
                team = LobbyRules.TeamsEnabled(teamCount) ? SmallestTeam(teamCount) : LobbyRules.NoTeam,
                joinOrder = _nextJoinOrder++,
            };
            _players.Add(player);
            SortBySlot();
            return player;
        }

        public bool Remove(int clientId)
        {
            int index = IndexOf(clientId);
            if (index < 0)
                return false;
            _players.RemoveAt(index);
            return true;
        }

        public bool Rename(int clientId, string name)
        {
            int index = IndexOf(clientId);
            if (index < 0)
                return false;
            LobbyPlayer player = _players[index];
            string cleaned = LobbyRules.CleanName(name, player.name);
            if (cleaned == player.name)
                return false;
            player.name = cleaned;
            _players[index] = player;
            return true;
        }

        public bool SetHost(int clientId, bool isHost)
        {
            int index = IndexOf(clientId);
            if (index < 0 || _players[index].isHost == isHost)
                return false;
            LobbyPlayer player = _players[index];
            player.isHost = isHost;
            _players[index] = player;
            return true;
        }

        /// <summary>Moves a player to a team. Refused when teams are off or the team does not exist.</summary>
        public bool SetTeam(int clientId, int team, int teamCount)
        {
            int index = IndexOf(clientId);
            if (index < 0 || !LobbyRules.TeamsEnabled(teamCount) || team < 0 || team >= teamCount)
                return false;
            if (_players[index].team == team)
                return false;
            LobbyPlayer player = _players[index];
            player.team = team;
            _players[index] = player;
            return true;
        }

        /// <summary>
        /// Brings every player's team in line with a new team count. Players whose team still
        /// exists stay on it; the rest go, in slot order, to whichever team is smallest.
        /// </summary>
        public void ApplyTeamCount(int teamCount)
        {
            bool teams = LobbyRules.TeamsEnabled(teamCount);
            for (int i = 0; i < _players.Count; i++)
            {
                LobbyPlayer player = _players[i];
                if (!teams || player.team >= teamCount)
                    player.team = LobbyRules.NoTeam;
                _players[i] = player;
            }

            if (!teams)
                return;

            for (int i = 0; i < _players.Count; i++)
            {
                if (_players[i].team >= 0)
                    continue;
                LobbyPlayer player = _players[i];
                player.team = SmallestTeam(teamCount);
                _players[i] = player;
            }
        }

        public int CountOnTeam(int team)
        {
            int count = 0;
            for (int i = 0; i < _players.Count; i++)
                if (_players[i].team == team)
                    count++;
            return count;
        }

        public void Clear()
        {
            _players.Clear();
            _nextJoinOrder = 0;
        }

        ///// Ownership /////

        /// <summary>The owner's client id, or -1 when nobody owns the lobby.</summary>
        public int OwnerId
        {
            get
            {
                for (int i = 0; i < _players.Count; i++)
                    if (_players[i].isOwner)
                        return _players[i].clientId;
                return -1;
            }
        }

        public bool IsOwner(int clientId) => clientId >= 0 && OwnerId == clientId;

        public bool TryGetOwner(out LobbyPlayer owner)
        {
            for (int i = 0; i < _players.Count; i++)
            {
                if (_players[i].isOwner)
                {
                    owner = _players[i];
                    return true;
                }
            }
            owner = default;
            return false;
        }

        /// <summary>
        /// Settles who owns the lobby. A player host owns their own lobby. Otherwise (a
        /// dedicated server) the player who has been in longest does: the first to join, and when
        /// they leave, the next by join order. Nobody when the lobby is empty, or when
        /// <paramref name="enabled"/> is false (a dedicated server outside lobby mode, whose rules
        /// come from its command line). True when the owner changed.
        /// </summary>
        public bool UpdateOwner(bool enabled)
        {
            int owner = -1;
            if (enabled && _players.Count > 0)
            {
                int best = -1;
                for (int i = 0; i < _players.Count; i++)
                {
                    LobbyPlayer candidate = _players[i];
                    if (best < 0 ||
                        (candidate.isHost && !_players[best].isHost) ||
                        (candidate.isHost == _players[best].isHost && candidate.joinOrder < _players[best].joinOrder))
                        best = i;
                }
                owner = _players[best].clientId;
            }

            bool changed = false;
            for (int i = 0; i < _players.Count; i++)
            {
                bool isOwner = _players[i].clientId == owner;
                if (_players[i].isOwner == isOwner)
                    continue;
                LobbyPlayer player = _players[i];
                player.isOwner = isOwner;
                _players[i] = player;
                changed = true;
            }
            return changed;
        }

        /// <summary>A client taking the server's roster as its own.</summary>
        public void Replace(LobbyPlayer[] players)
        {
            _players.Clear();
            if (players != null)
                _players.AddRange(players);
            SortBySlot();
        }

        public LobbyPlayer[] ToArray() => _players.ToArray();

        private int SmallestTeam(int teamCount)
        {
            int best = 0;
            int bestCount = int.MaxValue;
            for (int team = 0; team < teamCount; team++)
            {
                int count = CountOnTeam(team);
                if (count < bestCount)
                {
                    best = team;
                    bestCount = count;
                }
            }
            return best;
        }

        private int LowestFreeSlot()
        {
            for (int slot = 0; ; slot++)
            {
                bool taken = false;
                for (int i = 0; i < _players.Count && !taken; i++)
                    taken = _players[i].slot == slot;
                if (!taken)
                    return slot;
            }
        }

        private int IndexOf(int clientId)
        {
            for (int i = 0; i < _players.Count; i++)
                if (_players[i].clientId == clientId)
                    return i;
            return -1;
        }

        private void SortBySlot() => _players.Sort((a, b) => a.slot.CompareTo(b.slot));
    }
}
