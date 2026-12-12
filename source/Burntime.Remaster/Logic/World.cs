using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

using Burntime.Platform;
using Burntime.Platform.Resource;
using Burntime.Framework.States;
using Burntime.Remaster.Maps;
using Burntime.Remaster;

namespace Burntime.Remaster.Logic
{
    [Serializable]
    public class World : StateObject
    {
        public readonly float TimePerDay = 1.00f;
        public float RoundTime = (BurntimeClassic.Instance.Settings["game"].GetInt("roundtime") > 0) ? BurntimeClassic.Instance.Settings["game"].GetInt("roundtime") : 240; // default 240 seconds
        public int Difficulty;

        public StateLink<Map> map;
        public StateLink<Ways> ways;

        public Map Map
        {
            get { return map; }
            set { map = value; }
        }
        public Ways Ways
        {
            get { return ways; }
            set { ways = value; }
        }

        public StateLink<Interaction.VictoryCondition> VictoryCondition;
        public StateLinkList<Player> Players;
        public StateLinkList<Location> Locations;
        public StateLinkList<Character> AllCharacters;
        public StateLinkList<Trader> Traders;
        public StateLink<CharacterRespawn> Respawn;
        public IEnumerable<Item> AllItems => AllCharacters.SelectMany(character => character.Items)
            .Concat(Locations.SelectMany(location => location.Items))
            .Concat(Locations.SelectMany(location => location.Rooms)
                .SelectMany(room => room.Items))
            .Distinct();
        public int ActivePlayer;
        public float Time;
        public int Day;

        protected override void InitInstance(object[] parameter)
        {
            Players = Container.CreateLinkList<Player>();
            Locations = Container.CreateLinkList<Location>();
            AllCharacters = Container.CreateLinkList<Character>();
            Traders = Container.CreateLinkList<Trader>();

            Day = 1;
            Time = TimePerDay;
        }

        public void Update(float elapsed)
        {
            Time -= (TimePerDay / RoundTime) * elapsed; // TimeSpeed
            if (Time < 0)
                Time = 0;

            // old save game support
#warning TODO create OnLoadSave actions?
            if (Players.Count > 2 && Players[2].Character.FaceID == Players[3].Character.FaceID)
            {
                var usedFaces = new HashSet<int>();
                foreach (Player player in Players)
                {
                    if (player.Type == PlayerType.Human)
                        usedFaces.Add(player.Character.FaceID);
                    else
                    {
                        while (usedFaces.Contains(player.Character.FaceID))
                            player.Character.FaceID = Platform.Math.Random.Next(0, MenuScene.MAX_FACE_ID);
                        usedFaces.Add(player.Character.FaceID);
                    }
                }
            }
        }

        // logic
        public virtual void Turn()
        {
            Day++;
            Time = TimePerDay;

            TurnTraders(Traders);
            TurnLocations(Locations);

            foreach (Player player in Players)
            {
                if (player.IsDead)
                {
                    // Local combat may already have finished the death animation.
                    if (player.DiedThisRound)
                        ReleaseFollowers(player);
                    player.DiedThisRound = false;
                    player.Character.Location = null;
                    continue;
                }

                // A follower can die and remove itself during daily upkeep.
                for (int i = 0; i < player.Party.Count && !player.Character.IsDead;)
                {
                    Character member = player.Party[i];
                    member.Turn();
                    if (i < player.Party.Count && player.Party[i] == member)
                        i++;
                }

                // The server checks IsDead immediately after this turn.
                if (player.Character.IsDead)
                {
                    ReleaseFollowers(player);
                    player.IsDead = true;
                    player.DiedThisRound = true;
                    player.Character.Location = null;
                }
            }

            // handle respawnings
            Respawn.Object.Turn();
        }

        void ReleaseFollowers(Player player)
        {
            foreach (Location location in Locations)
                if (location.Player == player)
                    foreach (Character member in location.CampNPC)
                        member.Dismiss();

            for (int i = player.Party.Count - 1; i > 0; i--)
                player.Party[i].Dismiss();
        }

        public virtual void TurnLocations(StateLinkList<Location> LocationList)
        {
            for (int i = 0; i < LocationList.Count; i++)
            {
                LocationList[i].Turn();
            }
        }

        public virtual void TurnTraders(StateLinkList<Trader> TraderList)
        {
            ((ClassicGame)Container.Root).RuleBook.TurnTraders(TraderList);
        }
    }
}
