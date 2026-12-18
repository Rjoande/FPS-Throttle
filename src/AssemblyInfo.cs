using System.Reflection;

// Name and version other plugins can depend on with KSPAssemblyDependency.
[assembly: KSPAssembly("FPSThrottle", 0, 3)]

// Harmony must be loaded first: the MAS lever patches through it.
[assembly: KSPAssemblyDependency("0Harmony", 0, 0)]

[assembly: AssemblyTitle("FPS Throttle")]
