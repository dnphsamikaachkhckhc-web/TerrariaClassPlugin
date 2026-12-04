using System;
using Terraria;
using TerrariaApi.Server;
using TShockAPI;

namespace ForceMaster
{
    [ApiVersion(2, 1)]
    public class ForceMasterPlugin : TerrariaPlugin
    {
        public override string Name => "ForceMaster";
        public override Version Version => new Version(1, 0);
        public override string Author => "Shokuya";

        public ForceMasterPlugin(Main game) : base(game) { }

        public override void Initialize()
        {
            ServerApi.Hooks.GamePostInitialize.Register(this, OnPostInit);
        }

        private void OnPostInit(EventArgs args)
        {
            // 0 = Classic, 1 = Expert, 2 = Master, 3 = Journey
            Main.GameMode = 2;
            TSPlayer.All.SendData(PacketTypes.WorldInfo);
            TShock.Log.ConsoleInfo("[ForceMaster] World mode set to Master Mode (2).");
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                ServerApi.Hooks.GamePostInitialize.Deregister(this, OnPostInit);
            base.Dispose(disposing);
        }
    }
}
