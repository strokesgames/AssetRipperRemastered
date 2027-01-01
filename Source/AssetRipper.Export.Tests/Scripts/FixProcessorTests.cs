using AssetRipper.Export.Configuration;
using AssetRipper.Export.Tests.ProjectRepair;
using AssetRipper.Export.UnityProjects;
using AssetRipper.Export.UnityProjects.ProjectRepair;
using AssetRipper.Processing;
using AssetRipper.Processing.Assemblies;

namespace AssetRipper.Export.Tests.Scripts;

/// <summary>
/// Tests that an export really runs the fixes for scripts and libraries. Their own tests start each of them directly.
/// </summary>
internal class FixProcessorTests
{
	/// <summary>
	/// The names come first, because the next processor gives new ones to what is left. The libraries come last, because they get the code that was
	/// recovered.
	/// </summary>
	private static readonly Type[] Order =
	[
		typeof(GenericTypeNameProcessor),
		typeof(AccessorNameProcessor),
		typeof(ObfuscationRepairProcessor),
		typeof(UnmanagedConstraintRecoveryProcessor),
		typeof(AttributePropertyProcessor),
		typeof(PointerStubProcessor),
		typeof(SameSignatureProcessor),
		typeof(NestedTypeAccessProcessor),
		typeof(ClassLibraryKeyProcessor),
		typeof(InModifierProcessor),
		typeof(ObjectAttributeValueProcessor),
	];

	[Test]
	public async Task EveryExportRunsAllFixesInTheRightOrder()
	{
		IEnumerable<Type> processors = new SampleHandler(new FullConfiguration()).Processors.Select(processor => processor.GetType());

		await Assert.That(processors.Where(Order.Contains)).IsEquivalentTo(Order, TUnit.Assertions.Enums.CollectionOrdering.Matching);
	}

	/// <summary>
	/// The language version of the scripts depends on the version of the project. After a restart of the program no export has set it, and then no
	/// script would be the one that was exported.
	/// </summary>
	[Test]
	public async Task ARepairKnowsTheVersionOfTheProjectWithoutAnExport()
	{
		SmallGame game = await SmallGame.Export("namespace Game { public class Door : UnityEngine.MonoBehaviour { } }");
		FullConfiguration settings = new();

		ProjectRepairResult result = new ExportHandler(settings).RepairProject(game.Data, new ProjectRepairOptions("", null, false));

		using (Assert.Multiple())
		{
			await Assert.That(result.Outcome).IsEqualTo(ProjectRepairOutcome.NotRun);
			await Assert.That(result.Message).StartsWith("This folder is no export");
			await Assert.That(settings.Version).IsEqualTo(game.Data.ProjectVersion);
		}
	}

	private sealed class SampleHandler(FullConfiguration settings) : ExportHandler(settings)
	{
		public IEnumerable<IAssetProcessor> Processors => GetProcessors();
	}
}
