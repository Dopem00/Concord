using System.Runtime.CompilerServices;

// The parts ported from SkySteward keep SkySteward's internal helpers internal; Concord's tests (SkySteward's tests, ported) read them.
// Concord's command line (ProgramSteward.cs) uses only their public members.
[assembly: InternalsVisibleTo("Concord.Tests")]
