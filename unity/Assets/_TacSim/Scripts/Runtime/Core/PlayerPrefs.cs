using System.Collections.Generic;
using Saved = UnityEngine.PlayerPrefs;

namespace TacSim
{
    /// <summary>
    /// The settings that this computer keeps. It stands before Unity's class of the same name in every file of the client, so
    /// that a picture (`docs/interface/09-screens.md`) neither shows nor changes what the person at this computer has set.
    /// </summary>
    internal static class PlayerPrefs
    {
        /// <summary>While it is set, every setting comes from here and goes here.</summary>
        internal static Dictionary<string, object> InMemory;

        public static bool HasKey(string key) => InMemory?.ContainsKey(key) ?? Saved.HasKey(key);

        public static string GetString(string key, string otherwise) =>
            InMemory == null ? Saved.GetString(key, otherwise) : Held(key, otherwise);

        public static int GetInt(string key, int otherwise) =>
            InMemory == null ? Saved.GetInt(key, otherwise) : Held(key, otherwise);

        public static void SetString(string key, string value)
        {
            if (InMemory == null) Saved.SetString(key, value);
            else InMemory[key] = value;
        }

        public static void SetInt(string key, int value)
        {
            if (InMemory == null) Saved.SetInt(key, value);
            else InMemory[key] = value;
        }

        public static void DeleteKey(string key)
        {
            if (InMemory == null) Saved.DeleteKey(key);
            else InMemory.Remove(key);
        }

        public static void Save()
        {
            if (InMemory == null) Saved.Save();
        }

        private static T Held<T>(string key, T otherwise) => InMemory.TryGetValue(key, out object held) && held is T value ? value : otherwise;
    }
}
