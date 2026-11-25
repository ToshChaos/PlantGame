using UnityEngine;

namespace PlantGame.Core
{
    /// <summary>Art-direction palette, exact hexes from AGENTS.md 5.7 / docs/art-bible.md.</summary>
    public static class Palette
    {
        public static readonly Color CloudWhite = Hex("F4F8F6");
        public static readonly Color MistBlue   = Hex("BFD9EE");
        public static readonly Color SkyBlue    = Hex("6FA8DC");
        public static readonly Color DeepBlue   = Hex("2C5E8F");
        public static readonly Color LeafGreen  = Hex("5DB46B");
        public static readonly Color Moss       = Hex("2F7D4F");
        /// <summary>Seed colours: bamboo (vine seed), bean (beanstalk seed), succulent (dew seed); the puffball (shelf seed) is cloud white.</summary>
        public static readonly Color SeedBamboo = Hex("6BE23B");
        public static readonly Color SeedBean = Hex("8B4FD6");
        public static readonly Color SeedSucculent = Hex("2DBDAA");
        /// <summary>Mushroom caps (platform plant and its seed-source toadstools): blue with white spots, white stalks, glowing gills.
        /// Was red (D6453D) until 2026-11-25: the art bible keeps saturated red out of the palette.</summary>
        public static readonly Color MushroomCap = Color.Lerp(SkyBlue, DeepBlue, 0.35f);   // 578EC1: deep enough that the white spots read and the cap does not glow
        /// <summary>The Water Collector's rosette and basin: the dew seed's teal, deepened toward moss so the plant does not read as glow.</summary>
        public static readonly Color CollectorTeal = Color.Lerp(SeedSucculent, Moss, 0.35f);
        /// <summary>Yellow flowers on the bridge (white ones use cloud white).</summary>
        public static readonly Color FlowerYellow = Hex("F2C84B");
        /// <summary>The parachute leaf (pickup and the open glide canopy).</summary>
        public static readonly Color LeafYellow = Hex("F2D94E");
        /// <summary>Tree bark (trunks and branches).</summary>
        public static readonly Color Bark       = Hex("7B5638");
        /// <summary>Furrowed earth of the soil patches (planting spots).</summary>
        public static readonly Color Soil       = Hex("7A5230");
        /// <summary>HUD text accents: prompts and warnings in orange, labels in purple.</summary>
        public static readonly Color TextOrange = Hex("FF9A3C");
        public static readonly Color TextPurple = Hex("B58CFF");   // world focus highlight only
        public static readonly Color TextBlue = Hex("12365C");   // HUD indicator text
        /// <summary>Magic / accent only: glow, rim, water edge.</summary>
        public static readonly Color GlowCyan   = Hex("7CF2E6");
        /// <summary>Player character, default "Explorer" outfit: one colour per PlayerRole (Gold is also used by the can and UI).</summary>
        public static readonly Color PlayerSkin  = Hex("CC9473");
        public static readonly Color PlayerHair  = Hex("3E2212");
        public static readonly Color PlayerCloth = Hex("EDEBD6");
        public static readonly Color PlayerCloak = Hex("2C5E8F");
        public static readonly Color PlayerGear  = Hex("5C3A1E");
        public static readonly Color PlayerLeaf  = LeafGreen;
        public static readonly Color PlayerDark  = Hex("15161A");
        public static readonly Color Gold        = Hex("D9A441");

        /// <summary>"RRGGBB" (with or without #) to a colour. A mistyped hex is reported and comes back magenta, never as a silent black.</summary>
        public static Color Hex(string hex)
        {
            if (ColorUtility.TryParseHtmlString("#" + hex.TrimStart('#'), out var c)) return c;
            Debug.LogError("[PlantGame] Not a hex colour: \"" + hex + "\"");
            return Color.magenta;
        }
    }
}
