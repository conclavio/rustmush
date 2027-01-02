using UnityEngine;

namespace TacSim.World
{
    /// <summary>A ground that the map of the kit can paint: of a site where rigs drill, and of a fight. All meters count from its south-west corner.</summary>
    internal interface ITacSimMapGround
    {
        /// <summary>What is painted, in meters.</summary>
        Rect Shown { get; }
        /// <summary>How many cells that is, and how many points of the picture a cell has to a side.</summary>
        int CellsWide { get; }
        int CellsHigh { get; }
        int Fine { get; }
        /// <summary>The color of one point of a cell. The first row of cells is the south edge.</summary>
        Color ColorOf(int x, int y, int pointX, int pointY);
        /// <summary>The cell at a place, as an order names it.</summary>
        (int X, int Y) CellAt(Vector2 meters);
        bool SameGroundAs(ITacSimMapGround other);
    }
}
