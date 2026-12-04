using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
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

        // เก็บ IP -> ชื่อตัวละครตัวแรกที่เข้าเซิร์ฟเวอร์
        private ConcurrentDictionary<string, string> LockedCharacters = new ConcurrentDictionary<string, string>();
        private readonly object FileLock = new object();
        private string LockFilePath => Path.Combine(TShock.SavePath, "ip_character_lock.json");

        public override string Name => "IpCharacterLockAndAntiVpn";
        public override Version Version => new Version(1, 4, 0);
        public override string Author => "Shokuya";
        public override string Description => "Lock each IP to its first character, block VPN/Proxy, with Admin IP whitelist.";

        public IpLimitPlugin(Main game) : base(game) { }

        public override void Initialize()
        {
            LoadLockedCharacters();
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
            if (player == null || string.IsNullOrEmpty(player.IP) || string.IsNullOrEmpty(player.Name))
                return;

            string joiningIp = player.IP;
            string characterName = player.Name;

            // ยกเว้น IP แอดมิน, สิทธิ์ iplimit.bypass และ IP วงแลน
            if (IsAdminBypass(player, joiningIp) || IsPrivateOrLocalIp(joiningIp))
                return;

            // 1. เช็กว่า IP นี้เคยผูกกับตัวละครอื่นไว้หรือไม่
            if (LockedCharacters.TryGetValue(joiningIp, out string boundCharacter))
            {
                if (!string.Equals(boundCharacter, characterName, StringComparison.OrdinalIgnoreCase))
                {
                    player.Kick($"IP นี้ถูกผูกกับตัวละคร \"{boundCharacter}\" แล้ว ไม่สามารถเปลี่ยนไปใช้ตัวละครอื่นได้!");
                    args.Handled = true;
                    return;
                }
            }
            else
            {
                // เข้าครั้งแรกจาก IP นี้ -> ผูกกับตัวละครนี้ทันทีและบันทึกลงไฟล์
                LockedCharacters[joiningIp] = characterName;
                SaveLockedCharacters();
            }

            // 2. เช็ก VPN / Proxy
            _ = CheckAndKickVpnAsync(args.Who, joiningIp);
        }

        private void LoadLockedCharacters()
        {
            try
            {
                lock (FileLock)
                {
                    if (!File.Exists(LockFilePath))
                        return;

                    string json = File.ReadAllText(LockFilePath);
                    var dict = JsonSerializer.Deserialize<Dictionary<string, string>>(json);
                    if (dict != null)
                    {
                        LockedCharacters = new ConcurrentDictionary<string, string>(dict, StringComparer.OrdinalIgnoreCase);
                    }
                }
            }
            catch (Exception ex)
            {
                TShock.Log.ConsoleError($"[IpCharacterLock] Failed to load lock file: {ex.Message}");
            }
        }

        private void SaveLockedCharacters()
        {
            try
            {
                lock (FileLock)
                {
                    Directory.CreateDirectory(TShock.SavePath);
                    var snapshot = new Dictionary<string, string>(LockedCharacters);
                    string json = JsonSerializer.Serialize(snapshot, new JsonSerializerOptions { WriteIndented = true });
                    File.WriteAllText(LockFilePath, json);
                }
            }
            catch (Exception ex)
            {
                TShock.Log.ConsoleError($"[IpCharacterLock] Failed to save lock file: {ex.Message}");
            }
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
                    TShock.Log.ConsoleInfo($"[IpCharacterLock] Kicked {player.Name} ({ip}) - VPN/Proxy detected.");
                }
            }
            catch (Exception ex)
            {
                TShock.Log.ConsoleError($"[IpCharacterLock] VPN check error for {ip}: {ex.Message}");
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
