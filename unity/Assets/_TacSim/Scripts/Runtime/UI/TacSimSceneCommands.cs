namespace TacSim.UI
{
    /// <summary>
    /// The commands behind what the World window only reads: a recap (`+recap`), and how an NPC stands with the player and
    /// what they tell of a topic (`+npc/*`).
    /// </summary>
    public static class TacSimSceneCommands
    {
        public static string BuildRecapCommand(int? archivePage = null)
        {
            if (!archivePage.HasValue) return "+recap";
            int p = archivePage.Value < 0 ? 0 : archivePage.Value;
            return "+recap/archive " + p;
        }

        public static string BuildNpcRelationshipCommand(string npcName)
        {
            string clean = SanitizeToken(npcName, 64).Replace("=", string.Empty).Trim();
            return string.IsNullOrEmpty(clean) ? null : "+npc/relationship " + clean;
        }

        public static string BuildNpcLoreCommand(string npcName, string topic)
        {
            string cleanNpc = SanitizeToken(npcName, 64).Replace("=", string.Empty).Trim();
            string cleanTopic = SanitizeToken(topic, 128);
            if (string.IsNullOrEmpty(cleanNpc) || string.IsNullOrEmpty(cleanTopic)) return null;
            return "+npc/lore " + cleanNpc + "=" + cleanTopic;
        }

        private static string SanitizeToken(string raw, int maxLen)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            string cleaned = raw.Replace("\r", " ").Replace("\n", " ").Trim();
            if (cleaned.Length > maxLen) cleaned = cleaned.Substring(0, maxLen).Trim();
            return cleaned;
        }
    }
}
