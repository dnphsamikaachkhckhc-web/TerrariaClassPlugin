using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using Terraria;
using TerrariaApi.Server;
using TShockAPI;

namespace IpLimitPlugin
{
    [ApiVersion(2, 1)]
    public class IpLimitPlugin : TerrariaPlugin
    {
        // จำกัดให้ 1 IP เข้าได้แค่ 1 ตัวละคร
        private const int MaxPlayersPerIp = 1;

        // ใส่ IP ของแอดมินที่ต้องการยกเว้นไว้ตรงนี้
        private static readonly HashSet<string> AdminIps = new HashSet<string>
        {
            "123.45.67.89"
        };

        private static readonly HttpClient Http = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(4)
        };

        private static readonly ConcurrentDictionary<string, (bool IsVpn, DateTime ExpireAt)> IpCache
            = new ConcurrentDictionary<string, (bool, DateTime)>();

        public override string Name => "IpLimitAndAntiVpn";
        public override Version Version => new Version(1, 3, 0);
        public override string Author => "Shokuya";
        public override string Description => "Limit 1 player per IP, block VPN/Proxy, with Admin IP whitelist.";

        public IpLimitPlugin(Main game) : base(game) { }

        public override void Initialize()
        {
            ServerApi.Hooks.ServerJoin.Register(this, OnServerJoin);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                ServerApi.Hooks.ServerJoin.Deregister(this, OnServerJoin);
            }
            base.Dispose(disposing);
        }

        private void OnServerJoin(JoinEventArgs args)
        {
            var player = TShock.Players[args.Who];
            if (player == null || string.IsNullOrEmpty(player.IP))
                return;

            string joiningIp = player.IP;

            // ยกเว้น IP แอดมิน, สิทธิ์ iplimit.bypass และ IP วงแลน
            if (IsAdminBypass(player, joiningIp) || IsPrivateOrLocalIp(joiningIp))
                return;

            // 1. เช็กจำนวนตัวละครต่อ 1 IP (ห้ามเกิน 1 ตัว)
            int sameIpCount = TShock.Players
                .Count(p => p != null && p.Active && p.Index != player.Index && p.IP == joiningIp);

            if (sameIpCount >= MaxPlayersPerIp)
            {
                player.Kick("ห้ามนำตัวละครเข้าเซิร์ฟเวอร์เกิน 1 ตัวต่อ 1 IP!");
                args.Handled = true;
                return;
            }

            // 2. เช็ก VPN / Proxy
            _ = CheckAndKickVpnAsync(args.Who, joiningIp);
        }

        private bool IsAdminBypass(TSPlayer player, string ip)
        {
            return AdminIps.Contains(ip) || player.HasPermission("iplimit.bypass");
        }

        private async Task CheckAndKickVpnAsync(int playerIndex, string ip)
        {
            try
            {
                bool isVpn = await IsVpnOrProxyAsync(ip);
                if (!isVpn)
                    return;

                var player = TShock.Players[playerIndex];
                if (player != null && player.Active && player.IP == ip && !IsAdminBypass(player, ip))
                {
                    player.Kick("ไม่อนุญาตให้ใช้ VPN หรือ Proxy เข้าเซิร์ฟเวอร์!");
                    TShock.Log.ConsoleInfo($"[IpLimitAndAntiVpn] Kicked {player.Name} ({ip}) - VPN/Proxy detected.");
                }
            }
            catch (Exception ex)
            {
                TShock.Log.ConsoleError($"[IpLimitAndAntiVpn] VPN check error for {ip}: {ex.Message}");
            }
        }

        private async Task<bool> IsVpnOrProxyAsync(string ip)
        {
            if (IpCache.TryGetValue(ip, out var cached) && cached.ExpireAt > DateTime.UtcNow)
            {
                return cached.IsVpn;
            }

            string url = $"http://ip-api.com/json/{ip}?fields=status,proxy,hosting";
            string json = await Http.GetStringAsync(url);

            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            if (root.TryGetProperty("status", out var statusProp) && statusProp.GetString() == "success")
            {
                bool isProxy = root.TryGetProperty("proxy", out var proxyProp) && proxyProp.GetBoolean();
                bool isHosting = root.TryGetProperty("hosting", out var hostingProp) && hostingProp.GetBoolean();
                bool flagged = isProxy || isHosting;

                IpCache[ip] = (flagged, DateTime.UtcNow.AddHours(6));
                return flagged;
            }

            return false;
        }

        private bool IsPrivateOrLocalIp(string ip)
        {
            return ip == "127.0.0.1"
                || ip == "::1"
                || ip.StartsWith("192.168.")
                || ip.StartsWith("10.")
                || ip.StartsWith("172.16.") || ip.StartsWith("172.17.") || ip.StartsWith("172.18.")
                || ip.StartsWith("172.19.") || ip.StartsWith("172.2") || ip.StartsWith("172.30.") || ip.StartsWith("172.31.");
        }
    }
}
