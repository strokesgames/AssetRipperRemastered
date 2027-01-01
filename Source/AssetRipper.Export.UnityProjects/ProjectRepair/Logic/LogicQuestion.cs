using AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Logic;

/// <summary>
/// An assembly whose methods are compared with the ones from before the repair.
/// </summary>
/// <remarks>
/// All numbers are metadata tokens in the library of the game, see <see cref="MethodKey"/>.
/// </remarks>
/// <param name="Assembly">The name of the assembly.</param>
/// <param name="Library">The path of the new library that the compiler wrote.</param>
/// <param name="Stubs">The methods that had no code before the repair.</param>
/// <param name="Touched">The methods in files that changed. They are compared more thoroughly than the others.</param>
/// <param name="Replaced">The methods that were emptied or removed. They are not compared.</param>
/// <param name="Effects">The methods that a repair gave another start, <see cref="RepairEffect.ClearsStructure"/> or <see cref="RepairEffect.CallsBaseConstructor"/>.</param>
internal sealed record LogicQuestion(string Assembly, string Library, IReadOnlySet<int> Stubs, IReadOnlySet<int> Touched, IReadOnlySet<int> Replaced, IReadOnlyDictionary<int, RepairEffect> Effects);
