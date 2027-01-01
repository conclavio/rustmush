namespace TacSim.UI
{
    /// <summary>
    /// Brings the sentence of a second press into the list when the row of its act is the last that can be seen: nobody confirms what they could not read.
    /// It does so once for each first press, so that the player can scroll away again.
    /// </summary>
    internal sealed class TacSimArmedRow
    {
        private string _shown;

        /// <summary>Right after a draw of the list.</summary>
        internal void Look(TacSimKitList list, float height)
        {
            string armed = list.Table.Armed?.Key;
            if (armed == _shown) return;
            _shown = armed;
            if (armed != null && list.Deed is { } deed && deed.Needs > height) list.Show(armed);
        }
    }
}
