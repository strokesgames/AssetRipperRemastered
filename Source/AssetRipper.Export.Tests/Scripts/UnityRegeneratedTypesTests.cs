using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Export.UnityProjects.Scripts;
using System.Reflection.PortableExecutable;
using Srm = System.Reflection.Metadata;

namespace AssetRipper.Export.Tests.Scripts;

/// <summary>
/// Tests <see cref="UnityRegeneratedTypes"/> on a generated assembly read back through System.Reflection.Metadata.
/// </summary>
internal class UnityRegeneratedTypesTests
{
	private const TypeAttributes StaticClass = TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed | TypeAttributes.Class;

	[Test]
	public async Task UnityGeneratedRegistryAndModuleInitializationAreRecognized()
	{
		Dictionary<string, bool> results = Classify(builder =>
		{
			builder.AddType(null, "Assembly_CSharp__SFR", StaticClass, true);
			builder.AddType(null, "__UnityModuleInitialization", StaticClass, true);
		});

		using (Assert.Multiple())
		{
			await Assert.That(results["Assembly_CSharp__SFR"]).IsTrue();
			await Assert.That(results["__UnityModuleInitialization"]).IsTrue();
		}
	}

	[Test]
	[Arguments("Unity.Scripting")]
	[Arguments("UnityEngine.Scripting")]
	public async Task RequiredByAssemblyIsRecognizedInBothUnityNamespaces(string attributeNamespace)
	{
		Dictionary<string, bool> results = Classify(builder => builder.AddType(null, "Assembly_CSharp__SFR", StaticClass, true), attributeNamespace);

		await Assert.That(results["Assembly_CSharp__SFR"]).IsTrue();
	}

	[Test]
	public async Task GameTypesWithSimilarNamesAreKept()
	{
		Dictionary<string, bool> results = Classify(builder =>
		{
			builder.AddType(null, "Helper__SFR", StaticClass, false);
			builder.AddType("Game", "Thing__SFR", StaticClass, true);
			builder.AddType(null, "Instance__SFR", TypeAttributes.Public | TypeAttributes.Class, true);
			builder.AddType(null, "__SFR", StaticClass, true);
			builder.AddType(null, "UnityModuleInitialization", StaticClass, true);
		});

		using (Assert.Multiple())
		{
			await Assert.That(results["Helper__SFR"]).IsFalse().Because("it has no RequiredByAssembly attribute");
			await Assert.That(results["Thing__SFR"]).IsFalse().Because("it is in a namespace");
			await Assert.That(results["Instance__SFR"]).IsFalse().Because("it is not a static class");
			await Assert.That(results["__SFR"]).IsFalse().Because("the suffix alone is not an assembly registry name");
			await Assert.That(results["UnityModuleInitialization"]).IsFalse().Because("the name must match exactly");
		}
	}

	[Test]
	public async Task NestedTypesAreKept()
	{
		Dictionary<string, bool> results = Classify(builder =>
		{
			TypeDefinition outer = builder.AddType("Game", "Outer", TypeAttributes.Public | TypeAttributes.Class, false);
			builder.AddNestedType(outer, "Assembly_CSharp__SFR", TypeAttributes.NestedPublic | TypeAttributes.Abstract | TypeAttributes.Sealed | TypeAttributes.Class, true);
		});

		await Assert.That(results["Assembly_CSharp__SFR"]).IsFalse();
	}

	private static Dictionary<string, bool> Classify(Action<AssemblyBuilder> build, string attributeNamespace = "Unity.Scripting")
	{
		AssemblyBuilder builder = new(attributeNamespace);
		build(builder);
		using MemoryStream stream = new();
		builder.Module.Write(stream);
		stream.Position = 0;
		using PEReader peReader = new(stream);
		Srm.MetadataReader metadata = Srm.PEReaderExtensions.GetMetadataReader(peReader);
		Dictionary<string, bool> results = new(StringComparer.Ordinal);
		foreach (Srm.TypeDefinitionHandle handle in metadata.TypeDefinitions)
		{
			string name = metadata.GetString(metadata.GetTypeDefinition(handle).Name);
			if (name != "<Module>")
			{
				results[name] = UnityRegeneratedTypes.IsRegeneratedByUnity(metadata, handle);
			}
		}
		return results;
	}

	/// <summary>
	/// Builds a small assembly with static types whose methods may carry Unity's RequiredByAssembly attribute.
	/// </summary>
	private sealed class AssemblyBuilder
	{
		private readonly MemberReference requiredByAssembly;

		public AssemblyBuilder(string attributeNamespace)
		{
			Module = new ModuleDefinition("Assembly-CSharp.dll", KnownCorLibs.NetStandard_v2_0_0_0);
			AssemblyDefinition assembly = new("Assembly-CSharp", new Version(0, 0, 0, 0));
			assembly.Modules.Add(Module);
			AssemblyReference unity = new("UnityEngine.CoreModule", new Version(0, 0, 0, 0));
			Module.AssemblyReferences.Add(unity);
			TypeReference attribute = new(Module, unity, attributeNamespace, "RequiredByAssemblyAttribute");
			requiredByAssembly = new MemberReference(attribute, ".ctor", MethodSignature.CreateInstance(Module.CorLibTypeFactory.Void));
		}

		public ModuleDefinition Module { get; }

		public TypeDefinition AddType(string? @namespace, string name, TypeAttributes attributes, bool requiredByAssembly)
		{
			TypeDefinition type = CreateType(@namespace, name, attributes, requiredByAssembly);
			Module.TopLevelTypes.Add(type);
			return type;
		}

		public TypeDefinition AddNestedType(TypeDefinition owner, string name, TypeAttributes attributes, bool requiredByAssembly)
		{
			TypeDefinition type = CreateType(null, name, attributes, requiredByAssembly);
			owner.NestedTypes.Add(type);
			return type;
		}

		private TypeDefinition CreateType(string? @namespace, string name, TypeAttributes attributes, bool withAttribute)
		{
			TypeDefinition type = new(@namespace, name, attributes, Module.CorLibTypeFactory.Object.Type);
			MethodDefinition method = new("Register", MethodAttributes.Private | MethodAttributes.Static, MethodSignature.CreateStatic(Module.CorLibTypeFactory.Void));
			method.CilMethodBody = new CilMethodBody();
			method.CilMethodBody.Instructions.Add(CilOpCodes.Ret);
			if (withAttribute)
			{
				method.CustomAttributes.Add(new CustomAttribute(requiredByAssembly));
			}
			type.Methods.Add(method);
			return type;
		}
	}
}
