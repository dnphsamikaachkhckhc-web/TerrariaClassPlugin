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
        public override string Description => "Eye of Cthulhu normal AI with invulnerability during Phase 2 transformation only, 12584 max HP full heal, and Phantasmal Spheres every 10s.";
        public override Version Version => new Version(1, 9, 0, 0);

        private class EyeState
        {
            public bool Phase2Triggered = false;
            public bool IsTransforming = false;
            public int TransformSafetyTicks = 0;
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

            // เข้าสู่เฟส 2 ครั้งเดียว: เพิ่มเลือดสูงสุดจาก 4641 เป็น 12584, ฮีลเต็ม 100% และเริ่มท่าเปลี่ยนเฟส (อมตะ)
            if (!st.Phase2Triggered && (npc.life <= 4641 / 2 || npc.ai[0] >= 1f))
            {
                st.Phase2Triggered = true;
                st.IsTransforming = true;
                st.TransformSafetyTicks = 180; // กันค้างสูงสุด 3 วินาที (180 ticks) เผื่อ ai ของบอสไม่เปลี่ยนค่า
                st.SphereCooldownTicks = 600; // ทุก 10 วินาที (600 ticks)

                npc.lifeMax = 12584;
                npc.life = 12584;
                npc.dontTakeDamage = true;

                NetMessage.SendData(MessageID.SyncNPC, -1, -1, null, npc.whoAmI);
            }

            // ช่วงทำท่าเปลี่ยนเฟส: คงสถานะอมตะจนกว่าจะทำท่าเปลี่ยนเฟสเสร็จ
            if (st.IsTransforming)
            {
                npc.dontTakeDamage = true;
                st.TransformSafetyTicks--;

                // ใน AI ปกติของ Eye of Cthulhu ช่วงเปลี่ยนเฟส ai[0] มักอยู่ช่วง 1f..2f และเมื่อแปลงร่างเสร็จจะไปต่อที่ >= 3f
                // หรือเมื่อครบเวลาท่าเปลี่ยนเฟส
                bool finishedAnimation = npc.ai[0] >= 3f || st.TransformSafetyTicks <= 0;
                if (finishedAnimation)
                {
                    st.IsTransforming = false;
                    npc.dontTakeDamage = false;
                    NetMessage.SendData(MessageID.SyncNPC, -1, -1, null, npc.whoAmI);
                }
            }
            else if (npc.dontTakeDamage)
            {
                npc.dontTakeDamage = false;
                NetMessage.SendData(MessageID.SyncNPC, -1, -1, null, npc.whoAmI);
            }

            // เสก Phantasmal Sphere บนตำแหน่งผู้เล่นทุก 10 วินาที โดยไม่ทับ AI ปกติของบอสตา
            st.SphereCooldownTicks--;
            if (st.SphereCooldownTicks <= 0)
            {
                st.SphereCooldownTicks = 600;
                Player target = FindNearestAlivePlayer(npc.Center);
                if (target != null)
                {
                    SummonPhantasmalSphereOnPlayer(target);
                }
            }
        }

        private void SummonPhantasmalSphereOnPlayer(Player target)
        {
            if (target == null || !target.active || target.dead)
                return;

            Vector2 spawnPos = target.Center + new Vector2(0f, -150f);
            Vector2 velocity = target.Center - spawnPos;
            if (velocity == Vector2.Zero)
                velocity = new Vector2(0f, 1f);
            velocity.Normalize();
            velocity *= 12f;

            int projIndex = Projectile.NewProjectile(
                (IEntitySource)null,
                spawnPos,
                velocity,
                (int)ProjectileID.PhantasmalSphere,
                45,
                2f,
                (int)Main.myPlayer
            );

            if (projIndex >= 0 && projIndex < Main.maxProjectiles)
            {
                Main.projectile[projIndex].netUpdate = true;
                NetMessage.SendData(MessageID.SyncProjectile, -1, -1, null, projIndex);
            }
        }
    }
}
