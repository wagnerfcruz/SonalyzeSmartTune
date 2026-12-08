using System.Runtime.CompilerServices;

// The diagnosis route's own aggregation helpers are exercised directly by Resonalyze.Tests: the per-point leak rule is
// the whole point of Req. 15/19.5, and a test has to be able to hand it the spectra a car would produce.
[assembly: InternalsVisibleTo("Resonalyze.Tests")]