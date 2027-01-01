namespace AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;

/// <summary>
/// All repairs.
/// </summary>
internal static class ScriptRepairs
{
	/// <summary>
	/// The repairs. Those of the same <see cref="RepairLevel"/> are tried in this order.
	/// </summary>
	public static IReadOnlyList<IScriptRepair> All { get; } =
	[
		new AssemblyReferenceRepair(),
		new FrameworkLibraryRepair(),
		new TypeNameRepair(),
		new TypeArgumentRepair(),
		new ExtensionCallRepair(),
		new ReferenceComparisonRepair(),
		new NegatedNumberRepair(),
		new NarrowedNumberRepair(),
		new ArgumentCastRepair(),
		new CastRepair(),
		new CreateInstanceRepair(),
		new VariableRepair(),
		new StructureRepair(),
		new BaseConstructorRepair(),
		new PlayerTypeRepair(),
		new AnonymousTypeRepair(),
		new MissingMemberRepair(),
		new TupleNameRepair(),
		new ConstraintRepair(),
		new ModifierRepair(),
		new EmptyBodyRepair(),
		new PartRepair(),
		new MemberRepair(),
	];
}
