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

        /// <summary>The ambient light outside: in space and on the ground. An arena has the sky of its biome.</summary>
        public static readonly Color OutsideSky = new Color(0.24f, 0.30f, 0.38f);
        public static readonly Color OutsideEquator = new Color(0.16f, 0.20f, 0.26f);
        public static readonly Color OutsideGround = new Color(0.08f, 0.10f, 0.14f);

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

        /// <summary>The ambient light of the stations and the ship. It is one setting for the whole scene, so the stage director sets it for each view.</summary>
        public static void ApplyAmbient() => Apply(AmbientSky, AmbientEquator, AmbientGround);

        public static void ApplyOutsideAmbient(Color sky) => Apply(sky, OutsideEquator, OutsideGround);

        private static void Apply(Color sky, Color equator, Color ground)
        {
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = sky;
            RenderSettings.ambientEquatorColor = equator;
            RenderSettings.ambientGroundColor = ground;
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
