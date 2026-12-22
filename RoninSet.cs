using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.Localization;
using TerrariaApi.Server;
using TShockAPI;

namespace RoninSet
{
    [ApiVersion(2, 1)]
    public class RoninSet : TerrariaPlugin
    {
        public override string Name => "RoninSet";
        public override string Author => "Kamu";
        public override string Description => "Wandering Ronin Set - Katana & Muramasa Dash Slash";
        public override Version Version => new Version(2, 2, 0);

        // Pengaturan Skill
        private const int RequiredSwings = 7;    // Tiap 7x ayun -> Dash
        private const int DashDistanceTiles = 7; // Jarak dash horizontal (7 tile)

        // State per pemain
        private readonly bool[] roninActive = new bool[Main.maxPlayers];
        private readonly bool[] nightTextShown = new bool[Main.maxPlayers];
        private readonly int[] swingCount = new int[Main.maxPlayers];
        private readonly uint[] lastSwingTick = new uint[Main.maxPlayers];

        public RoninSet(Main game) : base(game) { }

        public override void Initialize()
        {
            ServerApi.Hooks.GameUpdate.Register(this, OnGameUpdate);
            ServerApi.Hooks.ServerLeave.Register(this, OnLeave);
            GetDataHandlers.PlayerUpdate += OnPlayerUpdate;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                ServerApi.Hooks.GameUpdate.Deregister(this, OnGameUpdate);
                ServerApi.Hooks.ServerLeave.Deregister(this, OnLeave);
                GetDataHandlers.PlayerUpdate -= OnPlayerUpdate;
            }
            base.Dispose(disposing);
        }

        private void OnLeave(LeaveEventArgs args)
        {
            int idx = args.Who;
            if (idx >= 0 && idx < Main.maxPlayers)
            {
                roninActive[idx] = false;
                nightTextShown[idx] = false;
                swingCount[idx] = 0;
                lastSwingTick[idx] = 0;
            }
        }

        private bool HasWanderingSet(Player player)
        {
            if (player == null || player.armor == null || player.armor.Length < 3)
                return false;

            int head = ItemID.RoninHat;   // Wandering Jingasa (4775)
            int body = ItemID.RoninShirt; // Wandering Yukata (4776)
            int legs = ItemID.RoninPants; // Wandering Geta (4777)

            bool main = player.armor[0].type == head &&
                        player.armor[1].type == body &&
                        player.armor[2].type == legs;

            bool vanity = player.armor.Length >= 13 &&
                          player.armor[10].type == head &&
                          player.armor[11].type == body &&
                          player.armor[12].type == legs;

            return main || vanity;
        }

        private bool IsRoninWeapon(int itemType)
        {
            return itemType == ItemID.Katana || itemType == ItemID.Muramasa;
        }

        private void SendCombatText(string text, Color color, Vector2 position)
        {
            NetMessage.SendData(
                119, -1, -1,
                NetworkText.FromLiteral(text),
                (int)color.PackedValue,
                position.X,
                position.Y
            );
        }

        private void PerformDashSlash(TSPlayer tsPlayer)
        {
            Player p = tsPlayer.TPlayer;
            int pIdx = p.whoAmI;
            int dir = p.direction; // 1 = kanan, -1 = kiri

            Vector2 startPos = p.position;
            float targetX = startPos.X;
            float targetY = startPos.Y;

            // 1. Cek tembok padat per 1 tile supaya berhenti sebelum menabrak blok
            for (int i = 1; i <= DashDistanceTiles; i++)
            {
                float checkX = startPos.X + (i * 16f * dir);
                int tileX = (int)((checkX + (dir > 0 ? p.width : 0)) / 16f);
                int tileYTop = (int)(startPos.Y / 16f);
                int tileYBot = (int)((startPos.Y + p.height - 1) / 16f);

                bool blocked = false;
                for (int ty = tileYTop; ty <= tileYBot; ty++)
                {
                    if (WorldGen.InWorld(tileX, ty) && Main.tile[tileX, ty] != null &&
                        Main.tile[tileX, ty].active() && Main.tileSolid[Main.tile[tileX, ty].type])
                    {
                        blocked = true;
                        break;
                    }
                }

                if (blocked) break;
                targetX = checkX;
            }

            // 2. Efek visual & suara Ninja Dodge tertinggal di posisi awal
            NetMessage.SendData(62, -1, -1, null, pIdx, 1);

            // 3. Teleport ke posisi akhir dash
            tsPlayer.Teleport(targetX, targetY);

            // 4. Hitbox jalur yang dilewati dash -> True Damage 2x damage senjata
            float minX = Math.Min(startPos.X, targetX);
            float maxX = Math.Max(startPos.X + p.width, targetX + p.width);
            float minY = startPos.Y - 16f;
            float maxY = startPos.Y + p.height + 16f;
            Rectangle dashPath = new Rectangle(
                (int)minX,
                (int)minY,
                (int)(maxX - minX),
                (int)(maxY - minY)
            );

            int trueDmg = p.HeldItem.damage * 2;
            Color textColor = p.HeldItem.type == ItemID.Muramasa ? Color.CornflowerBlue : Color.LightYellow;

            for (int n = 0; n < Main.maxNPCs; n++)
            {
                NPC npc = Main.npc[n];
                if (npc == null || !npc.active || npc.friendly || npc.dontTakeDamage || npc.lifeMax <= 5)
                    continue;

                if (dashPath.Intersects(npc.Hitbox))
                {
                    npc.life -= trueDmg;
                    if (npc.life <= 0)
                    {
                        npc.life = 0;
                        npc.checkDead();
                    }
                    NetMessage.SendData(23, -1, -1, null, npc.whoAmI);
                    SendCombatText($"⚔ -{trueDmg}", textColor, new Vector2(npc.Center.X, npc.Top.Y - 24f));
                }
            }
        }

        // Deteksi ayunan langsung dari paket PlayerUpdate (bisa deteksi walaupun klik kiri ditahan)
        private void OnPlayerUpdate(object sender, GetDataHandlers.PlayerUpdateEventArgs args)
        {
            if (args.Player == null || !args.Player.Active) return;

            Player p = args.Player.TPlayer;
            int pIdx = p.whoAmI;

            if (!HasWanderingSet(p) || !IsRoninWeapon(p.HeldItem.type))
                return;

            if (!args.Control.IsUsingItem)
                return;

            // Jeda minimal per ayunan berdasarkan useAnimation senjata
            uint minDelay = (uint)Math.Max(10, p.HeldItem.useAnimation - 2);
            if (Main.GameUpdateCount - lastSwingTick[pIdx] < minDelay)
                return;

            lastSwingTick[pIdx] = Main.GameUpdateCount;
            swingCount[pIdx]++;

            if (swingCount[pIdx] >= RequiredSwings)
            {
                swingCount[pIdx] = 0;
                PerformDashSlash(args.Player);
            }
        }

        private void OnGameUpdate(EventArgs args)
        {
            foreach (TSPlayer tsPlayer in TShock.Players)
            {
                if (tsPlayer == null || !tsPlayer.Active) continue;

                Player p = tsPlayer.TPlayer;
                int pIdx = p.whoAmI;
                bool hasSet = HasWanderingSet(p);
                bool hasWeapon = IsRoninWeapon(p.HeldItem.type);
                bool isNowActive = hasSet && hasWeapon;

                // 1. Pasif malam hari (mulai 7:30 PM): cukup pakai set Ronin
                bool isNightStealth = hasSet && !Main.dayTime;
                if (isNightStealth && !nightTextShown[pIdx])
                {
                    nightTextShown[pIdx] = true;
                    SendCombatText("☾ NIGHT STANCE", Color.MediumPurple, new Vector2(p.Center.X, p.Top.Y - 40f));
                }
                else if (!isNightStealth && nightTextShown[pIdx])
                {
                    nightTextShown[pIdx] = false;
                }

                if (isNightStealth)
                {
                    p.aggro -= 400;
                }

                // 2. RONIN STANCE
                if (isNowActive && !roninActive[pIdx])
                {
                    roninActive[pIdx] = true;
                    SendCombatText("⚔ RONIN STANCE", Color.Gold, new Vector2(p.Center.X, p.Top.Y - 24f));
                }
                else if (!isNowActive && roninActive[pIdx])
                {
                    roninActive[pIdx] = false;
                    swingCount[pIdx] = 0;
                    lastSwingTick[pIdx] = 0;
                }
            }
        }
    }
}
