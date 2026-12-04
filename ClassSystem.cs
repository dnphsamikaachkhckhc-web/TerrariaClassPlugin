using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using TerrariaApi.Server;

namespace EyePhase2Pattern
{
    [ApiVersion(2, 1)]
    public class EyePhase2Pattern : TerrariaPlugin
    {
        public override string Name => "EyePhase2Pattern";
        public override string Author => "Shokuya";
        public override string Description => "Eye of Cthulhu Phase 2 rework without chat alerts.";
        public override Version Version => new Version(1, 2, 0, 0);

        private enum BossPhaseState
        {
            Normal,
            Transitioning,
            HoverAbovePlayer,
            Dashing
        }

        private class EyeState
        {
            public bool Phase2Triggered = false;
            public BossPhaseState State = BossPhaseState.Normal;
            public int StateTimerTicks = 0;
            public int SphereCooldownTicks = 0;
            public Vector2 DashDirection = Vector2.Zero;
        }

        private readonly Dictionary<int, EyeState> _eyeStates = new Dictionary<int, EyeState>();

        public EyePhase2Pattern(Main game) : base(game) { }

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

            // เข้าสู่เฟส 2 ครั้งแรก: อมตะชั่วคราว + เพิ่มเลือดสูงสุดจาก 4641 เป็น 12584 และฮีล 100%
            if (!st.Phase2Triggered && (npc.life <= 4641 / 2 || npc.ai[0] >= 1f))
            {
                st.Phase2Triggered = true;
                st.State = BossPhaseState.Transitioning;
                st.StateTimerTicks = 60; // อมตะช่วงเข้าสู่เฟส 2 นาน 1 วินาที (60 ticks)
                st.SphereCooldownTicks = 600; // เสก Phantasmal Sphere ทุก 10 วินาที (600 ticks)

                npc.lifeMax = 12584;
                npc.life = 12584;
                npc.dontTakeDamage = true;

                NetMessage.SendData(MessageID.SyncNPC, -1, -1, null, npc.whoAmI);
            }

            if (!st.Phase2Triggered)
                return;

            Player target = FindNearestAlivePlayer(npc.Center);
            if (target == null)
                return;

            switch (st.State)
            {
                case BossPhaseState.Transitioning:
                    npc.dontTakeDamage = true;
                    npc.velocity *= 0.85f;
                    st.StateTimerTicks--;

                    if (st.StateTimerTicks <= 0)
                    {
                        npc.dontTakeDamage = false;
                        st.State = BossPhaseState.HoverAbovePlayer;
                        st.StateTimerTicks = 180; // อยู่บนหัวและพุ่งชนภายใน 3 วินาที (180 ticks)
                        NetMessage.SendData(MessageID.SyncNPC, -1, -1, null, npc.whoAmI);
                    }
                    break;

                case BossPhaseState.HoverAbovePlayer:
                    npc.dontTakeDamage = false;

                    // ลอยอยู่เหนือหัวผู้เล่นประมาณ 180px
                    Vector2 abovePos = target.Center + new Vector2(0f, -180f);
                    npc.velocity = (abovePos - npc.Center) * 0.14f;

                    Vector2 lookDir = target.Center - npc.Center;
                    if (lookDir != Vector2.Zero)
                        npc.rotation = (float)Math.Atan2(lookDir.Y, lookDir.X) - MathHelper.PiOver2;

                    // เสก Phantasmal Sphere บนหัวผู้เล่นทุกๆ 10 วินาที
                    st.SphereCooldownTicks--;
                    if (st.SphereCooldownTicks <= 0)
                    {
                        st.SphereCooldownTicks = 600;
                        SpawnPhantasmalSphereAbovePlayer(target);
                    }

                    // ครบ 3 วินาทีตอนอยู่บนหัว -> พุ่งชนใส่ผู้เล่น
                    st.StateTimerTicks--;
                    if (st.StateTimerTicks <= 0)
                    {
                        Vector2 dashVec = target.Center - npc.Center;
                        if (dashVec == Vector2.Zero)
                            dashVec = new Vector2(0f, 1f);
                        dashVec.Normalize();

                        st.DashDirection = dashVec;
                        npc.velocity = st.DashDirection * 24f;
                        st.State = BossPhaseState.Dashing;
                        st.StateTimerTicks = 35;
                        NetMessage.SendData(MessageID.SyncNPC, -1, -1, null, npc.whoAmI);
                    }
                    break;

                case BossPhaseState.Dashing:
                    npc.velocity = st.DashDirection * 24f;
                    npc.rotation = (float)Math.Atan2(npc.velocity.Y, npc.velocity.X) - MathHelper.PiOver2;

                    st.SphereCooldownTicks--;
                    if (st.SphereCooldownTicks <= 0)
                    {
                        st.SphereCooldownTicks = 600;
                        SpawnPhantasmalSphereAbovePlayer(target);
                    }

                    st.StateTimerTicks--;
                    if (st.StateTimerTicks <= 0)
                    {
                        st.State = BossPhaseState.HoverAbovePlayer;
                        st.StateTimerTicks = 180;
                    }
                    break;
            }
        }

        private void SpawnPhantasmalSphereAbovePlayer(Player target)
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
                NPC.GetNoneSource(),
                spawnPos,
                velocity,
                ProjectileID.PhantasmalSphere,
                45,
                2f,
                Main.myPlayer
            );

            if (projIndex >= 0 && projIndex < Main.maxProjectiles)
            {
                Main.projectile[projIndex].netUpdate = true;
                NetMessage.SendData(MessageID.SyncProjectile, -1, -1, null, projIndex);
            }
        }
    }
}
