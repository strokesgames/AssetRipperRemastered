using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Import.Skipping;
using AssetRipper.Import.Structure.Assembly;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.Primitives;
using AssetRipper.SerializationLogic;
using AssetRipper.SourceGenerated.Extensions;

namespace AssetRipper.Export.Tests.Skipping;

/// <summary>
/// A script with damaged metadata has no fields, and does not leave an incomplete type behind that the next asset would be read with.
/// </summary>
internal class ScriptTypeTests
{
	[Test]
	public async Task TypeWithADamagedFieldIsNeverReturnedIncomplete()
	{
		BaseManager manager = new(_ => { });
		manager.Add(CreateAssembly());
		ScriptIdentifier damaged = new("Assembly-CSharp", "", "Damaged");

		bool first = manager.TryGetSerializableType(damaged, UnityVersion.V_2022, out SerializableType? firstType, out string? firstReason);
		bool second = manager.TryGetSerializableType(damaged, UnityVersion.V_2022, out SerializableType? secondType, out string? secondReason);
		bool intact = manager.TryGetSerializableType(new ScriptIdentifier("Assembly-CSharp", "", "Intact"), UnityVersion.V_2022, out SerializableType? intactType, out _);

		using (Assert.Multiple())
		{
			await Assert.That(first).IsFalse();
			await Assert.That(firstType).IsNull();
			await Assert.That(firstReason).IsNotEmpty();
			await Assert.That(second).IsFalse().Because("the cache must not hold the type that was only partly read");
			await Assert.That(secondType).IsNull();
			await Assert.That(secondReason).IsEqualTo(firstReason);
			await Assert.That(intact).IsTrue();
			await Assert.That(intactType).IsNotNull();
			await Assert.That(manager.Skipped.Count).IsEqualTo(1).Because("the type is reported once, not once for every asset");
		}
	}

	/// <summary>
	/// The second field of the script Damaged has no signature.
	/// </summary>
	private static AssemblyDefinition CreateAssembly()
	{
		AssemblyDefinition assembly = new("Assembly-CSharp", new Version(0, 0, 0, 0));
		ModuleDefinition module = new("Assembly-CSharp.dll", KnownCorLibs.MsCorLib_v4_0_0_0);
		assembly.Modules.Add(module);
		TypeDefinition damaged = new(null, "Damaged", TypeAttributes.Public | TypeAttributes.Class);
		damaged.Fields.Add(CreateField(module, "first"));
		damaged.Fields.Add(new FieldDefinition("second", FieldAttributes.Public, (FieldSignature?)null));
		module.TopLevelTypes.Add(damaged);
		TypeDefinition intact = new(null, "Intact", TypeAttributes.Public | TypeAttributes.Class);
		intact.Fields.Add(CreateField(module, "first"));
		module.TopLevelTypes.Add(intact);
		return assembly;
	}

	private static FieldDefinition CreateField(ModuleDefinition module, string name)
	{
		return new FieldDefinition(name, FieldAttributes.Public, new FieldSignature(module.CorLibTypeFactory.Int32));
	}
}
