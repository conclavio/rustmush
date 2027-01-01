namespace TacSim.UI
{
    /// <summary>The six sections of the tab Works &amp; yard that have recipes: one page for all of them.</summary>
    public sealed partial class TacSimHudController
    {
        internal TacSimWorksCatalogView WorksCatalog { get; private set; }

        partial void PutWorksCatalog()
        {
            WorksCatalog = new TacSimWorksCatalogView(this, Works, _uiFont);
            for (var section = TacSimWorksSection.Refining; section <= TacSimWorksSection.HeavyYard; section++) Works.Put(section, WorksCatalog);
        }
    }
}
