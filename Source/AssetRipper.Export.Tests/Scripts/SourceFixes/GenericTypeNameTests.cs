using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Processing.Assemblies;
using AssetRipper.SourceGenerated.Classes.ClassID_115;
using AssetRipper.SourceGenerated.Extensions;

namespace AssetRipper.Export.Tests.Scripts.SourceFixes;

/// <summary>
/// Tests that generic types get the number back that an obfuscator removed from their names (CS0246, CS0305).
/// </summary>
internal class GenericTypeNameTests
{
	private const string Library = "Game.Library";
	private const string Scripts = "Assembly-CSharp";

	private static readonly (string, string)[] Sources =
	[
		(Library, """
			using System;

			namespace Game
			{
				public class Cache<TKey, TValue>
				{
					public TValue Value;
					public TValue Find(TKey key) { return Value; }
					public class Entry { public int Index; }
					public struct Slot<TExtra> { public TExtra Extra; }
				}

				public class UsesAttribute : Attribute
				{
					public UsesAttribute(Type type) { }
				}
			}
			"""),
		(Scripts, """
			namespace Game
			{
				[Uses(typeof(Cache<int, string>))]
				public class Names : Cache<int, string>
				{
					public Cache<int, string>.Entry[] Entries = new Cache<int, string>.Entry[1];
					public Cache<string, int>.Slot<bool> Slot;

					public string Read(Cache<int, string> other)
					{
						other.Value = "door";
						return other.Find(3) + Entries[0].Index;
					}
				}
			}
			"""),
	];

	[Test]
	public async Task TypesOfOtherAssembliesAreFoundAgain()
	{
		FaultyGame game = await FaultyGame.Create(RemoveNumbers, Sources);

		ExportedGame before = await game.Export(typeof(GenericTypeNameProcessor));
		ExportedGame after = await game.Export();

		string script = after.GetScript("Names");
		using (Assert.Multiple())
		{
			await Assert.That(before.ErrorCodes).Contains("CS0305").Or.Contains("CS0246").Because("the name of the type has no arguments");
			await Assert.That(after.Errors).IsEmpty();
			await Assert.That(script).Contains("[Uses(typeof(Cache<int, string>))]").And.Contains("class Names : Cache<int, string>").And.Contains("Cache<string, int>.Slot<bool> Slot;");
		}
	}

	[Test]
	public async Task TypeThatAScriptAssetNamesKeepsItsName()
	{
		FaultyGame game = await FaultyGame.Create(loaded =>
		{
			RemoveNumbers(loaded);
			IMonoScript script = loaded.Collection.CreateMonoScript();
			script.Namespace = "Game";
			script.ClassName_R = "Cache";
			script.AssemblyName = $"{Library}.dll";
		}, Sources);
		LoadedGame loaded = game.Load();

		new GenericTypeNameProcessor(_ => new HashSet<string>([Library, Scripts])).Process(loaded.Data);

		using (Assert.Multiple())
		{
			await Assert.That(loaded.GetType("Game.Cache").Name!.Value).IsEqualTo("Cache");
			await Assert.That(loaded.GetType("Game.Cache").NestedTypes.Select(t => t.Name!.Value)).IsEquivalentTo(["Entry", "Slot`1"]);
		}
	}

	[Test]
	public async Task ReferencesOfAModuleWithoutTablesAreFollowed()
	{
		FaultyGame game = await FaultyGame.Create(RemoveNumbers, Sources);
		LoadedGame loaded = game.Load();
		ModuleDefinition library = loaded.Modules[Library];
		AssemblyDefinition assembly = new("Built", new Version(0, 0, 0, 0));
		ModuleDefinition module = new("Built.dll", new AssemblyReference(loaded.Data.AssemblyManager.Mscorlib!));
		assembly.Modules.Add(module);
		loaded.Data.AssemblyManager.Add(assembly);
		// Cpp2IL builds modules like this one. They have no tables of their references as long as nobody writes them.
		TypeReference cache = new(module, new AssemblyReference(library.Assembly!), "Game", "Cache");
		GenericInstanceTypeSignature instance = cache.MakeGenericInstanceType(loaded.Data.AssemblyManager.RuntimeContext, [module.CorLibTypeFactory.Int32, module.CorLibTypeFactory.String]);
		TypeDefinition user = new("Game", "User", TypeAttributes.Public, module.CorLibTypeFactory.Object.Type);
		module.TopLevelTypes.Add(user);
		MethodDefinition method = new("Read", MethodAttributes.Public | MethodAttributes.Static, MethodSignature.CreateStatic(module.CorLibTypeFactory.Void));
		user.Methods.Add(method);
		MemberReference find = new(instance.ToTypeDefOrRef(), "Find", loaded.GetType("Game.Cache").Methods.Single(m => m.Name == "Find").Signature);
		method.CilMethodBody = new();
		method.CilMethodBody.Instructions.Add(CilOpCodes.Ldftn, find);
		method.CilMethodBody.Instructions.Add(CilOpCodes.Pop);
		method.CilMethodBody.Instructions.Add(CilOpCodes.Ret);

		new GenericTypeNameProcessor(_ => new HashSet<string>([Library, Scripts, "Built"])).Process(loaded.Data);

		using (Assert.Multiple())
		{
			await Assert.That(module.GetImportedTypeReferences()).IsEmpty();
			await Assert.That(cache.Name!.Value).IsEqualTo("Cache`2");
			await Assert.That(find.TryResolve(loaded.Data.AssemblyManager.RuntimeContext, out _)).IsTrue();
		}
	}

	[Test]
	public async Task GameWithTheNumbersIsNotChanged()
	{
		FaultyGame game = await FaultyGame.Create(_ => { }, Sources);

		ExportedGame before = await game.Export(typeof(GenericTypeNameProcessor));
		ExportedGame after = await game.Export();

		using (Assert.Multiple())
		{
			await Assert.That(before.Errors).IsEmpty();
			await Assert.That(after.AllText).IsEqualTo(before.AllText);
		}
	}

	private static void RemoveNumbers(LoadedGame game)
	{
		// The type of an attribute is text in the file, so it has no entry in the table, and it is only found as long as nothing has another name.
		foreach (CustomAttribute attribute in game.GetType("Game.Names").CustomAttributes)
		{
			if (attribute.Signature?.FixedArguments is [{ Element: GenericInstanceTypeSignature { GenericType: TypeReference { Name.Value: "Cache`2" } type } }])
			{
				type.Name = "Cache";
			}
		}
		foreach (ModuleDefinition module in game.Modules.Values)
		{
			foreach (TypeReference type in module.GetImportedTypeReferences().Where(t => t.Name!.Value is "Cache`2" or "Slot`1").ToList())
			{
				type.Name = type.Name!.Value[..^2];
			}
			foreach (TypeDefinition type in module.GetAllTypes().Where(t => t.Name!.Value is "Cache`2" or "Slot`1").ToList())
			{
				type.Name = type.Name!.Value[..^2];
			}
		}
	}
}
