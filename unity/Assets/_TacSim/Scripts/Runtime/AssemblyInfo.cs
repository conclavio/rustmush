using System.Runtime.CompilerServices;

// The tests and dev catalog runner are assemblies of their own and call `internal` members of this one.
[assembly: InternalsVisibleTo("TacSim.Client.Tests")]
[assembly: InternalsVisibleTo("TacSim.CatalogRunner")]
