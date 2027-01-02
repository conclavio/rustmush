using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>Each test presses the real button and reads the line that leaves the client (unit CL.2c).</summary>
    public sealed class TacSimDeadControlTests
    {
        [SetUp]
        public void Rest()
        {
            TacSimSecondPress.DropWaiting();
            Time.unscaledTime = 100f;
        }

        [TearDown]
        public void PutBack()
        {
            TacSimSecondPress.DropWaiting();
            Time.unscaledTime = 0f;
        }

        [Test]
        public void ARigActionTheClientDoesNotKnow_StaysInTheClient()
        {
            var root = new GameObject("RigWordRoot");
            try
            {
                var coord = root.AddComponent<TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                coord.Hud.ShowLoginOverlay(false);
                var sent = new List<string>();
                coord.OnCommandDispatched += sent.Add;
                coord.ExecutePlayerCommand("surface:fly");
                coord.ExecutePlayerCommand("surface:family:quartz");
                CollectionAssert.IsEmpty(sent, "B-008");
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        internal static string RepoPath(string relative)
        {
            for (string dir = Directory.GetCurrentDirectory(); !string.IsNullOrEmpty(dir); dir = Directory.GetParent(dir)?.FullName)
                if (File.Exists(Path.Combine(dir, relative))) return Path.Combine(dir, relative);
            throw new FileNotFoundException(relative);
        }
    }
}
