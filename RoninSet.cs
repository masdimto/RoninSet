using System;
using System.Collections.Generic;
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
        public override string Description => "Wandering Ronin Vanity Set Combo & Night Stealth";
        public override Version Version => new Version(1, 2, 1);

        // Tracking state per pemain
        private readonly bool[] roninComboActive = new bool[Main.maxPlayers];
        private readonly bool[] nightTextShown = new bool[Main.maxPlayers];
        private readonly bool[] zenithActive = new bool[Main.maxPlayers];
        private readonly int[] roninStacks = new int[Main.maxPlayers];
        private readonly int[] tneHealStacks = new int[Main.maxPlayers];
        private readonly int[] terraBurstStacks = new int[Main.maxPlayers];

        private static readonly HashSet<int> RoninWeapons = new HashSet<int>
        {
            ItemID.Katana,
            ItemID.Muramasa,
            ItemID.NightsEdge,
            ItemID.TrueNightsEdge,
            ItemID.TerraBlade,
            ItemID.Zenith
        };

        // Daftar buff potion pendukung melee untuk Zenith
        private static readonly int[] ZenithMeleeBuffs = new int[]
        {
            BuffID.Wrath,
            BuffID.Rage,
            BuffID.Endurance,
            BuffID.Ironskin,
            BuffID.Regeneration,
            BuffID.Swiftness,
            BuffID.Tipsy,
            BuffID.Sharpened
        };

        public RoninSet(Main game) : base(game) { }

        public override void Initialize()
        {
            ServerApi.Hooks.GameUpdate.Register(this, OnGameUpdate);
            ServerApi.Hooks.NpcStrike.Register(this, OnNpcStrike);
            ServerApi.Hooks.ServerLeave.Register(this, OnLeave);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                ServerApi.Hooks.GameUpdate.Deregister(this, OnGameUpdate);
                ServerApi.Hooks.NpcStrike.Deregister(this, OnNpcStrike);
                ServerApi.Hooks.ServerLeave.Deregister(this, OnLeave);
            }
            base.Dispose(disposing);
        }

        private void OnLeave(LeaveEventArgs args)
        {
            int idx = args.Who;
            if (idx >= 0 && idx < Main.maxPlayers)
            {
                roninComboActive[idx] = false;
                nightTextShown[idx] = false;
                zenithActive[idx] = false;
                roninStacks[idx] = 0;
                tneHealStacks[idx] = 0;
                terraBurstStacks[idx] = 0;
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

        private void SpawnGreenExplosion(Vector2 position, int ownerIdx)
        {
            int projIdx = Projectile.NewProjectile(
                Projectile.GetNoneSource(),
                position.X,
                position.Y,
                0f,
                0f,
                ProjectileID.ChlorophyteOrb,
                0,
                0f,
                ownerIdx
            );

            if (projIdx >= 0 && projIdx < Main.maxProjectiles)
            {
                Main.projectile[projIdx].friendly = true;
                Main.projectile[projIdx].hostile = false;
                Main.projectile[projIdx].timeLeft = 1; // Langsung pecah jadi partikel Dust hijau
                NetMessage.SendData(27, -1, -1, null, projIdx);
            }
        }

        private void OnGameUpdate(EventArgs args)
        {
            foreach (TSPlayer tsPlayer in TShock.Players)
            {
                if (tsPlayer == null || !tsPlayer.Active) continue;

                Player p = tsPlayer.TPlayer;
                int pIdx = p.whoAmI;
                int held = p.HeldItem.type;
                bool hasSet = HasWanderingSet(p);
                bool isNowActive = hasSet && RoninWeapons.Contains(held);
                bool isHoldingZenith = hasSet && held == ItemID.Zenith;

                // 1. Teks & Status Ronin Stance / Zenith (muncul sekali saat baru aktif)
                if (isNowActive && !roninComboActive[pIdx])
                {
                    roninComboActive[pIdx] = true;
                    if (isHoldingZenith)
                    {
                        zenithActive[pIdx] = true;
                        SendCombatText("★ ECLIPSE MASTERY", Color.Gold, new Vector2(p.Center.X, p.Top.Y - 24f));
                    }
                    else
                    {
                        SendCombatText("⚔ RONIN STANCE", Color.Gold, new Vector2(p.Center.X, p.Top.Y - 24f));
                    }
                }
                else if (isNowActive && isHoldingZenith && !zenithActive[pIdx])
                {
                    zenithActive[pIdx] = true;
                    SendCombatText("★ ECLIPSE MASTERY", Color.Gold, new Vector2(p.Center.X, p.Top.Y - 24f));
                }
                else if (!isHoldingZenith && zenithActive[pIdx])
                {
                    zenithActive[pIdx] = false;
                }

                if (!isNowActive && roninComboActive[pIdx])
                {
                    roninComboActive[pIdx] = false;
                    zenithActive[pIdx] = false;
                    roninStacks[pIdx] = 0;
                    tneHealStacks[pIdx] = 0;
                    terraBurstStacks[pIdx] = 0;
                }

                // 2. Pasif Zenith: Semua buff potion pendukung melee selama dipegang
                if (isHoldingZenith && Main.GameUpdateCount % 60 == 0)
                {
                    foreach (int buffId in ZenithMeleeBuffs)
                    {
                        tsPlayer.SetBuff(buffId, 180, true);
                    }
                }

                // 3. Pasif malam hari: Stealth (aggro -= 400) + teks NIGHT STANCE
                bool isNightStealth = isNowActive && !Main.dayTime;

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
            }
        }

        private void OnNpcStrike(NpcStrikeEventArgs args)
        {
            if (args.Player == null || args.Npc == null || args.Npc.friendly || args.Handled)
                return;

            Player p = args.Player;
            int held = p.HeldItem.type;

            if (!HasWanderingSet(p) || !RoninWeapons.Contains(held))
                return;

            // Zenith murni pasif buff, tidak ada combo hit
            if (held == ItemID.Zenith)
                return;

            int pIdx = p.whoAmI;
            NPC npc = args.Npc;

            // 1. True Night's Edge: Lifesteal +10 HP tiap 10 hit
            if (held == ItemID.TrueNightsEdge)
            {
                tneHealStacks[pIdx]++;
                if (tneHealStacks[pIdx] >= 10)
                {
                    tneHealStacks[pIdx] = 0;
                    if (p.statLife < p.statLifeMax2)
                    {
                        p.statLife = Math.Min(p.statLife + 10, p.statLifeMax2);
                        p.HealEffect(10);
                        NetMessage.SendData(16, -1, -1, null, pIdx);
                    }
                }
            }

            // 2. Terra Blade: Ledakan hijau tiap 10 hit (VERDANT!)
            if (held == ItemID.TerraBlade)
            {
                terraBurstStacks[pIdx]++;
                if (terraBurstStacks[pIdx] >= 10)
                {
                    terraBurstStacks[pIdx] = 0;
                    int explodeDmg = (int)(args.Damage * 2.0f);

                    npc.life -= explodeDmg;
                    if (npc.life <= 0)
                    {
                        npc.life = 0;
                        npc.checkDead();
                    }
                    NetMessage.SendData(23, -1, -1, null, npc.whoAmI);

                    SpawnGreenExplosion(npc.Center, pIdx);
                    SendCombatText($"✦ VERDANT! -{explodeDmg}", Color.LimeGreen, new Vector2(npc.Center.X, npc.Top.Y - 40f));
                }
                return;
            }

            // 3. Combo 5 hit (Katana, Muramasa, Night's Edge, True Night's Edge)
            roninStacks[pIdx]++;
            if (roninStacks[pIdx] >= 5)
            {
                roninStacks[pIdx] = 0;
                int bonusDmg = 0;
                string text = "";
                Color color = Color.Gold;

                if (held == ItemID.Katana)
                {
                    bonusDmg = (int)(args.Damage * 0.6f);
                    p.AddBuff(BuffID.Swiftness, 180);
                    text = $"⚡ QUICKDRAW! -{bonusDmg}";
                    color = Color.LightYellow;
                }
                else if (held == ItemID.Muramasa || held == ItemID.NightsEdge)
                {
                    bonusDmg = (int)(args.Damage * 1.0f);
                    if (Main.rand.NextFloat() < 0.3f) // Chance 30%
                    {
                        npc.AddBuff(BuffID.Confused, 180);
                    }
                    text = $"☾ SHADOW FLOW! -{bonusDmg}";
                    color = Color.MediumPurple;
                }
                else if (held == ItemID.TrueNightsEdge)
                {
                    bonusDmg = (int)(args.Damage * 1.4f);
                    npc.AddBuff(BuffID.Confused, 180);
                    text = $"☾ MOONLIGHT! -{bonusDmg}";
                    color = Color.MediumPurple;
                }

                if (bonusDmg > 0)
                {
                    npc.life -= bonusDmg;
                    if (npc.life <= 0)
                    {
                        npc.life = 0;
                        npc.checkDead();
                    }
                    NetMessage.SendData(23, -1, -1, null, npc.whoAmI);
                    SendCombatText(text, color, new Vector2(npc.Center.X, npc.Top.Y - 24f));
                }
            }
        }
    }
}
