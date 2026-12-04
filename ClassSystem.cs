using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using TerrariaApi.Server;
using TShockAPI;

namespace BossFireworksPlugin
{
    [ApiVersion(2, 1)]
    public class BossFireworks : TerrariaPlugin
    {
        public override string Name => "BossFireworks";
        public override string Author => "Shokuya";
        public override string Description => "Launch fireworks, show boss damage, and grant 100% Master Mode boss pet on solo kills (excluding event bosses).";
        public override Version Version => new Version(1, 5, 0, 0);

        private readonly Random _rng = new Random();
        private readonly HashSet<int> _processedBosses = new HashSet<int>();

        // เก็บดาเมจแยกตาม [key ของบอส] -> [ชื่อผู้เล่น -> ดาเมจรวม]
        private readonly Dictionary<int, Dictionary<string, long>> _bossDamageTracker =
            new Dictionary<int, Dictionary<string, long>>();

        private static readonly int[] FireworkIds =
        {
            ProjectileID.RocketFireworkRed,
            ProjectileID.RocketFireworkGreen,
            ProjectileID.RocketFireworkBlue,
            ProjectileID.RocketFireworkYellow
        };

        // บอสอีเวนต์ที่จะยกเว้นไม่แจกสัตว์เลี้ยง
        private static readonly HashSet<int> EventBossIds = new HashSet<int>
        {
            // Old One's Army
            NPCID.DD2DarkMageT1,
            NPCID.DD2DarkMageT3,
            NPCID.DD2OgreT2,
            NPCID.DD2OgreT3,
            NPCID.DD2Betsy,

            // Pumpkin Moon
            NPCID.MourningWood,
            NPCID.Pumpking,

            // Frost Moon
            NPCID.Everscream,
            NPCID.SantaNK1,
            NPCID.IceQueen,

            // Pirate Invasion
            NPCID.PirateShip,

            // Martian Madness
            NPCID.MartianSaucer,
            NPCID.MartianSaucerCore
        };

        // ตารางบอสหลัก -> ไอเทมสัตว์เลี้ยง Master Mode
        private static readonly Dictionary<int, int> MasterBossPetItems = new Dictionary<int, int>
        {
            { NPCID.KingSlime, ItemID.KingSlimePetItem },
            { NPCID.EyeofCthulhu, ItemID.EyeOfCthulhuPetItem },
            { NPCID.EaterofWorldsHead, ItemID.EaterOfWorldsPetItem },
            { NPCID.EaterofWorldsBody, ItemID.EaterOfWorldsPetItem },
            { NPCID.EaterofWorldsTail, ItemID.EaterOfWorldsPetItem },
            { NPCID.BrainofCthulhu, ItemID.BrainOfCthulhuPetItem },
            { NPCID.QueenBee, ItemID.QueenBeePetItem },
            { NPCID.SkeletronHead, ItemID.SkeletronPetItem },
            { NPCID.Deerclops, ItemID.DeerclopsPetItem },
            { NPCID.WallofFlesh, ItemID.WallOfFleshGoatMountItem },
            { NPCID.QueenSlimeBoss, ItemID.QueenSlimePetItem },
            { NPCID.Retinazer, ItemID.TwinsPetItem },
            { NPCID.Spazmatism, ItemID.TwinsPetItem },
            { NPCID.TheDestroyer, ItemID.DestroyerPetItem },
            { NPCID.SkeletronPrime, ItemID.SkeletronPrimePetItem },
            { NPCID.Plantera, ItemID.PlanteraPetItem },
            { NPCID.Golem, ItemID.GolemPetItem },
            { NPCID.DukeFishron, ItemID.DukeFishronPetItem },
            { NPCID.HallowBoss, ItemID.FairyQueenPetItem },
            { NPCID.CultistBoss, ItemID.LunaticCultistPetItem },
            { NPCID.MoonLordCore, ItemID.MoonLordPetItem }
        };

        public BossFireworks(Main game) : base(game) { }

        public override void Initialize()
        {
            ServerApi.Hooks.NpcStrike.Register(this, OnNpcStrike);
            ServerApi.Hooks.NpcAIUpdate.Register(this, OnNpcAIUpdate);
            ServerApi.Hooks.NpcKilled.Register(this, OnNpcKilled);
            ServerApi.Hooks.GameUpdate.Register(this, OnGameUpdate);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                ServerApi.Hooks.NpcStrike.Deregister(this, OnNpcStrike);
                ServerApi.Hooks.NpcAIUpdate.Deregister(this, OnNpcAIUpdate);
                ServerApi.Hooks.NpcKilled.Deregister(this, OnNpcKilled);
                ServerApi.Hooks.GameUpdate.Deregister(this, OnGameUpdate);
            }
            base.Dispose(disposing);
        }

        private void OnNpcStrike(NpcStrikeEventArgs args)
        {
            NPC npc = args.Npc;
            if (npc == null || !npc.active || !IsTrackedBoss(npc))
                return;

            string playerName = GetAttackerName(args);
            if (string.IsNullOrWhiteSpace(playerName))
                return;

            int damage = Math.Max(0, args.Damage);
            if (damage <= 0)
                return;

            int trackingKey = GetBossTrackingKey(npc);

            if (!_bossDamageTracker.TryGetValue(trackingKey, out Dictionary<string, long> damageByPlayer))
            {
                damageByPlayer = new Dictionary<string, long>();
                _bossDamageTracker[trackingKey] = damageByPlayer;
            }

            if (damageByPlayer.TryGetValue(playerName, out long currentDamage))
                damageByPlayer[playerName] = currentDamage + damage;
            else
                damageByPlayer[playerName] = damage;
        }

        private bool IsTrackedBoss(NPC npc)
        {
            return npc.boss ||
                   npc.type == NPCID.EaterofWorldsHead ||
                   npc.type == NPCID.EaterofWorldsBody ||
                   npc.type == NPCID.EaterofWorldsTail;
        }

        private int GetBossTrackingKey(NPC npc)
        {
            if (npc.type == NPCID.EaterofWorldsHead ||
                npc.type == NPCID.EaterofWorldsBody ||
                npc.type == NPCID.EaterofWorldsTail)
            {
                return -NPCID.EaterofWorldsHead;
            }

            if (npc.type == NPCID.Retinazer || npc.type == NPCID.Spazmatism)
            {
                return -NPCID.Retinazer;
            }

            return npc.whoAmI;
        }

        private string GetAttackerName(NpcStrikeEventArgs args)
        {
            if (args.Player != null && args.Player.active && !string.IsNullOrWhiteSpace(args.Player.name))
                return args.Player.name;

            if (args.Npc != null && args.Npc.lastInteraction >= 0 && args.Npc.lastInteraction < Main.maxPlayers)
            {
                Player lastPlayer = Main.player[args.Npc.lastInteraction];
                if (lastPlayer != null && lastPlayer.active && !string.IsNullOrWhiteSpace(lastPlayer.name))
                    return lastPlayer.name;
            }

            return null;
        }

        private void OnGameUpdate(EventArgs args)
        {
            for (int i = 0; i < Main.maxNPCs; i++)
            {
                NPC npc = Main.npc[i];
                if (npc == null || !npc.active || !IsTrackedBoss(npc))
                {
                    if (_processedBosses.Remove(i))
                    {
                        _bossDamageTracker.Remove(i);
                    }
                }
            }
        }

        private static NPC ExtractNpcFromArgs(EventArgs args)
        {
            if (args == null)
                return null;

            Type t = args.GetType();
            PropertyInfo prop = t.GetProperty("Npc", BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
            if (prop?.GetValue(args) is NPC propNpc)
                return propNpc;

            FieldInfo field = t.GetField("Npc", BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
            if (field?.GetValue(args) is NPC fieldNpc)
                return fieldNpc;

            return null;
        }

        private void OnNpcAIUpdate(EventArgs args)
        {
            NPC npc = ExtractNpcFromArgs(args);
            if (npc == null || !npc.active || !IsTrackedBoss(npc))
                return;

            if (npc.life <= 0)
            {
                HandleBossDefeated(npc);
            }
        }

        private void OnNpcKilled(NpcKilledEventArgs args)
        {
            if (args?.npc == null)
                return;

            NPC npc = args.npc;
            if (!IsTrackedBoss(npc))
                return;

            HandleBossDefeated(npc);
        }

        private void HandleBossDefeated(NPC boss)
        {
            if (!IsBossFullyDefeated(boss))
                return;

            int trackingKey = GetBossTrackingKey(boss);
            if (!_processedBosses.Add(trackingKey))
                return;

            SpawnBossFireworks(boss);
            BroadcastDefeatAndReward(boss, trackingKey);
            _bossDamageTracker.Remove(trackingKey);
        }

        private bool IsBossFullyDefeated(NPC boss)
        {
            if (boss.type == NPCID.EaterofWorldsHead ||
                boss.type == NPCID.EaterofWorldsBody ||
                boss.type == NPCID.EaterofWorldsTail)
            {
                for (int i = 0; i < Main.maxNPCs; i++)
                {
                    if (i == boss.whoAmI) continue;
                    NPC other = Main.npc[i];
                    if (other != null && other.active && other.life > 0 &&
                        (other.type == NPCID.EaterofWorldsHead ||
                         other.type == NPCID.EaterofWorldsBody ||
                         other.type == NPCID.EaterofWorldsTail))
                    {
                        return false;
                    }
                }
            }

            if (boss.type == NPCID.Retinazer || boss.type == NPCID.Spazmatism)
            {
                int siblingType = boss.type == NPCID.Retinazer ? NPCID.Spazmatism : NPCID.Retinazer;
                for (int i = 0; i < Main.maxNPCs; i++)
                {
                    if (i == boss.whoAmI) continue;
                    NPC other = Main.npc[i];
                    if (other != null && other.active && other.life > 0 && other.type == siblingType)
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        private void SpawnBossFireworks(NPC boss)
        {
            int fireworkCount = 12;
            Vector2 center = boss.Center;

            for (int i = 0; i < fireworkCount; i++)
            {
                int projType = FireworkIds[_rng.Next(FireworkIds.Length)];

                float offsetX = _rng.Next(-90, 91);
                float offsetY = _rng.Next(-30, 31);
                float velX = (float)(_rng.NextDouble() * 4.0 - 2.0);
                float velY = -((float)(_rng.NextDouble() * 6.0 + 7.0));

                int index = Projectile.NewProjectile(
                    NPC.GetBossSpawnSource(boss.whoAmI),
                    center.X + offsetX,
                    center.Y + offsetY,
                    velX,
                    velY,
                    projType,
                    0,
                    0f,
                    Main.myPlayer
                );

                if (index >= 0 && index < Main.maxProjectiles)
                {
                    Main.projectile[index].friendly = true;
                    Main.projectile[index].hostile = false;
                    NetMessage.SendData((int)PacketTypes.ProjectileNew, -1, -1, null, index);
                }
            }

            TSPlayer.All.SendInfoMessage($"[FIREWORKS] {boss.FullName.ToUpperInvariant()} HAS BEEN DEFEATED! FIREWORKS LAUNCHING!");
        }

        private void BroadcastDefeatAndReward(NPC boss, int trackingKey)
        {
            int activePlayersCount = TShock.Players.Count(p => p != null && p.Active);

            Dictionary<string, long> damageMap = _bossDamageTracker.TryGetValue(trackingKey, out var map)
                ? map
                : new Dictionary<string, long>();

            bool isSolo = (damageMap.Count == 1) || (activePlayersCount == 1 && damageMap.Count <= 1);

            if (isSolo)
            {
                TSPlayer.All.SendSuccessMessage("YOU SOLOED THE BOSS? THAT'S INSANE!!!!! :3");
                TSPlayer.All.SendSuccessMessage("OMGGGGGGG");

                TryGrantSoloMasterPet(boss, damageMap);
            }
            else
            {
                TSPlayer.All.SendSuccessMessage("YEPPPPP YOU GUYS DEFEATED THE BOSS >:D");
            }

            if (damageMap.Count == 0)
            {
                TSPlayer.All.SendInfoMessage("BOSS DAMAGE: NO RECORDED PLAYER DAMAGE.");
                return;
            }

            List<KeyValuePair<string, long>> sortedDamage = damageMap
                .OrderByDescending(kv => kv.Value)
                .ToList();

            TSPlayer.All.SendInfoMessage($"=== {boss.FullName.ToUpperInvariant()} DAMAGE BREAKDOWN ===");
            int rank = 1;
            foreach (var entry in sortedDamage)
            {
                TSPlayer.All.SendInfoMessage($"{rank}. {entry.Key.ToUpperInvariant()}: {entry.Value:N0} DMG");
                rank++;
            }
        }

        private void TryGrantSoloMasterPet(NPC boss, Dictionary<string, long> damageMap)
        {
            if (EventBossIds.Contains(boss.type))
                return;

            if (!MasterBossPetItems.TryGetValue(boss.type, out int petItemId))
                return;

            TSPlayer soloPlayer = null;

            if (damageMap.Count == 1)
            {
                string soloName = damageMap.Keys.First();
                soloPlayer = TShock.Players.FirstOrDefault(p =>
                    p != null && p.Active && p.Name.Equals(soloName, StringComparison.OrdinalIgnoreCase));
            }
            else
            {
                soloPlayer = TShock.Players.FirstOrDefault(p => p != null && p.Active);
            }

            if (soloPlayer == null)
                return;

            soloPlayer.GiveItem(petItemId, 1);

            string itemName = Lang.GetItemNameValue(petItemId);
            TSPlayer.All.SendSuccessMessage(
                $"[SOLO REWARD] {soloPlayer.Name.ToUpperInvariant()} RECEIVED 100% MASTER BOSS PET: {itemName.ToUpperInvariant()}!"
            );
        }
    }
}
