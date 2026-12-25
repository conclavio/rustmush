using UnityEngine;
using UnityEngine.Rendering;

namespace TacSim.World
{
    /// <summary>How bright the stations and the ship are. Every number to tune by eye is here.</summary>
    public static class InteriorLighting
    {
        public static readonly Color AmbientSky = new Color(0.46f, 0.52f, 0.60f);
        public static readonly Color AmbientEquator = new Color(0.33f, 0.37f, 0.43f);
        public static readonly Color AmbientGround = new Color(0.20f, 0.22f, 0.25f);

        /// <summary>Each lamp of the room where the player stands, and of the other rooms.</summary>
        public const float ActiveRoomLamp = 6.5f;
        public const float OtherRoomLamp = 3.2f;

        /// <summary>A room gets about one lamp for each square of this side, and four at most.</summary>
        public const float LampSpacingM = 12f;
        public const int MaxLampsPerRoom = 4;
        /// <summary>How far a lamp reaches, in lengths of the part of the room that it lights.</summary>
        public const float LampReach = 1.5f;

        /// <summary>The one lamp of a compartment of the ship. The alert light of the bridge is a share of it.</summary>
        public const float ShipLamp = 4.6f;

        /// <summary>The light line of a door is a hint, not a lamp.</summary>
        public static readonly Color DoorLine = new Color(0.04f, 0.19f, 0.25f);

        /// <summary>Sets the ambient light of the scene. The simulator arena sets its own, so leaving it calls this again.</summary>
        public static void ApplyAmbient()
        {
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = AmbientSky;
            RenderSettings.ambientEquatorColor = AmbientEquator;
            RenderSettings.ambientGroundColor = AmbientGround;
        }

        /// <summary>How many lamps hang along each side of a room of this size.</summary>
        public static (int x, int y) LampGrid(Vector2 size)
        {
            int nx = Mathf.Clamp(Mathf.RoundToInt(size.x / LampSpacingM), 1, MaxLampsPerRoom);
            int ny = Mathf.Clamp(Mathf.RoundToInt(size.y / LampSpacingM), 1, MaxLampsPerRoom);
            while (nx * ny > MaxLampsPerRoom)
            {
                if (ny == 1 || (nx > 1 && size.x / nx < size.y / ny)) nx--;
                else ny--;
            }
            return (nx, ny);
        }
    }
}
