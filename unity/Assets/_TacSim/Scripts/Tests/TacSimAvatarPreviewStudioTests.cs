using NUnit.Framework;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    [TestFixture]
    public sealed class TacSimAvatarPreviewStudioTests
    {
        // B-326: the camera stands at +Z and looks back, and a character faces its own +Z.
        [Test]
        public void ThePreviewOpensAndResetsOnTheFace()
        {
            var go = new GameObject("AvatarPreviewStudioTest");
            try
            {
                var studio = go.AddComponent<TacSimAvatarPreviewStudio>();
                studio.EnsureInitialized();
                Assert.AreEqual(0f, studio.CurrentYawDeg);

                studio.RotateYaw(35f);
                Assert.AreEqual(35f, studio.CurrentYawDeg);
                studio.ResetPose();
                Assert.AreEqual(0f, studio.CurrentYawDeg);
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }
    }
}
