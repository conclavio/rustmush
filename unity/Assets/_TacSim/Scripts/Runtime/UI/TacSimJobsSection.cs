namespace TacSim.UI
{
    /// <summary>The sections of the tab Jobs &amp; crew, in the order of its sidebar. The first one is open when nobody has been there.</summary>
    internal enum TacSimJobsSection { Board, InHand, Crew, Passengers, Salvage, Post }

    /// <summary>The form that lies open in `Post a job` or in `Salvage`. What its lists offer is asked for while it does.</summary>
    internal enum TacSimJobsForm { None, Haul, Escort, Authorize, Retrieval, Evidence }

    internal static class TacSimJobsSections
    {
        internal static string NameOf(TacSimJobsSection section) => section == TacSimJobsSection.InHand ? "In hand" : section == TacSimJobsSection.Post ? "Post a job" : section.ToString();
    }
}
