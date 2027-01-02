namespace TacSim.UI
{
    /// <summary>The section `Operations` of the tab Works &amp; yard.</summary>
    public sealed partial class TacSimHudController
    {
        internal TacSimOperationsView OperationsPage { get; private set; }

        partial void PutOperations()
        {
            OperationsPage = new TacSimOperationsView(Works.Host.Into, Works.Host.Lists, _uiFont, Works.Acts, () => Works.Feeds, id => Works.State.Refusals.Of(id), Works.State.Refusals.Turned);
            OperationsPage.OnChanged += Works.Draw;
            Works.Put(TacSimWorksSection.Operations, OperationsPage);
        }
    }
}
