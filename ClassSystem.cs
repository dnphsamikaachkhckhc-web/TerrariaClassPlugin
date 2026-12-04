using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using TerrariaApi.Server;

namespace EyePhase2Sphere
{
    [ApiVersion(2, 1)]
    public class EyePhase2Sphere : TerrariaPlugin
    {
        public override string Name => "EyePhase2Sphere";
        public override string Author => "Shokuya";
        public override string Description => "Eye of Cthulhu normal AI with test invulnerability, 12584 max HP full heal on Phase 2, and Phantasmal Spheres every 10s.";
        public override Version Version => new Version(1, 12, 0, 0);

        private const bool TestInvulnerable = true;

        private class EyeState
        {
            public bool Phase2Triggered = false;
            public int ReSyncTicks = 0;
            public int SphereCooldownTicks = 600;
        }

        private readonly Dictionary<int, EyeState> _eyeStates = new Dictionary<int, EyeState>();

        public EyePhase2Sphere(Main game) : base(game) { }

        public override void Initialize()
        {
            ServerApi.Hooks.NpcAIUpdate.Register(this, OnNpcAIUpdate);
            ServerApi.Hooks.NpcKilled.Register(this, OnNpcKilled);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                ServerApi.Hooks.NpcAIUpdate.Deregister(this, OnNpcAIUpdate);
                ServerApi.Hooks.NpcKilled.Deregister(this, OnNpcKilled);
            }
            base.Dispose(disposing);
        }

        private void OnNpcKilled(NpcKilledEventArgs args)
        {
            if (args?.npc != null)
                _eyeStates.Remove(args.npc.whoAmI);
        }

        private Player FindNearestAlivePlayer(Vector2 origin)
        {
            Player best = null;
            float bestDist = float.MaxValue;

            for (int i = 0; i < Main.maxPlayers; i++)
            {
                Player p = Main.player[i];
                if (p != null && p.active && !p.dead)
                {
                    float dist = Vector2.Distance(origin, p.Center);
                    if (dist < bestDist)
                    {
                        bestDist = dist;
                        best = p;
                    }
                }
            }

            return best;
        }

        private void OnNpcAIUpdate(NpcAiUpdateEventArgs args)
        {
            NPC npc = args.Npc;
            if (npc == null || !npc.active || npc.type != NPCID.EyeofCthulhu)
                return;

            if (!_eyeStates.TryGetValue(npc.whoAmI, out EyeState st))
            {
                st = new EyeState();
                _eyeStates[npc.whoAmI] = st;
            }

            // สถานะอมตะสำหรับช่วงเทส
            if (npc.dontTakeDamage != TestInvulnerable)
            {
                npc.dontTakeDamage = TestInvulnerable;
                NetMessage.SendData(MessageID.SyncNPC, -1, -1, null, npc.whoAmI);
            }

            // ตรวจจับเข้าสู่เฟส 2 ครั้งเดียว: เพิ่มเลือดสูงสุดจาก 4641 เป็น 12584 และฮีลเต็ม 100%
            if (!st.Phase2Triggered && (npc.life <= 4641 / 2 || (npc.ai[0] >= 1f && npc.life < npc.lifeMax)))
            {
                st.Phase2Triggered = true;
                st.ReSyncTicks = 5;
                st.SphereCooldownTicks = 600; // ทุก 10 วินาที (600 ticks)

                npc.lifeMax = 12584;
                npc.life = 12584;
                npc.dontTakeDamage = TestInvulnerable;

                NetMessage.SendData(MessageID.SyncNPC, -1, -1, null, npc.whoAmI);
            }

            // ย้ำซิงก์เลือดสูงสุด 12584 ตอนเริ่มเข้าเฟส 2 กันค่าหลุด
            if (st.ReSyncTicks > 0)
            {
                st.ReSyncTicks--;
                if (npc.lifeMax != 12584)
                    npc.lifeMax = 12584;
                if (npc.dontTakeDamage != TestInvulnerable)
                    npc.dontTakeDamage = TestInvulnerable;

                NetMessage.SendData(MessageID.SyncNPC, -1, -1, null, npc.whoAmI);
            }

            // บอสตาเสก Phantasmal Sphere พุ่งใส่ผู้เล่นทุก 10 วินาที โดยไม่ทับ AI ปกติของบอสตา
            st.SphereCooldownTicks--;
            if (st.SphereCooldownTicks <= 0)
            {
                st.SphereCooldownTicks = 600;
                Player target = FindNearestAlivePlayer(npc.Center);
                if (target != null)
                {
                    SummonPhantasmalSphereAtPlayer(target);
                }
            }
        }

        private void SummonPhantasmalSphereAtPlayer(Player target)
        {
            if (target == null || !target.active || target.dead)
                return;

            Vector2 spawnPos = target.Center + new Vector2(0f, -140f);
            Vector2 dir = target.Center - spawnPos;
            if (dir == Vector2.Zero)
                dir = new Vector2(0f, 1f);
            dir.Normalize();

            float speed = 15f;
            Vector2 velocity = dir * speed;

            int projIndex = Projectile.NewProjectile(
                (IEntitySource)null,
                spawnPos,
                velocity,
                (int)ProjectileID.PhantasmalSphere,
                45,
                2f,
                255
            );

            if (projIndex >= 0 && projIndex < Main.maxProjectiles)
            {
                Projectile proj = Main.projectile[projIndex];
                proj.velocity = velocity;
                proj.hostile = true;
                proj.friendly = false;
                proj.netUpdate = true;
                NetMessage.SendData(MessageID.SyncProjectile, -1, -1, null, projIndex);
            }
        }
    }
}
