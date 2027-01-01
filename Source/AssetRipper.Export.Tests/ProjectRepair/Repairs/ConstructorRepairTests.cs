using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;

namespace AssetRipper.Export.Tests.ProjectRepair.Repairs;

/// <summary>
/// Tests <see cref="StructureRepair"/> and <see cref="BaseConstructorRepair"/>.
/// </summary>
internal class ConstructorRepairTests
{
	private const string Bases = """
		public class Part { protected internal int size; protected Part(int size) { this.size = size; } }
		public class Knob : Part { private string name; public int Speed = 5; public Knob(int size, string name) : base(size) { this.name = name; } public int Get() { return size + name.Length; } }
		""";

	/// <summary>
	/// The native compiler has put the code of the base constructor into the derived one.
	/// </summary>
	private static void InlineBaseConstructor(ModuleDefinition module)
	{
		MethodDefinition constructor = RepairFixture.FindMethod(module, "Knob", ".ctor");
		FieldDefinition size = RepairFixture.FindType(module, "Part").Fields.Single(field => field.Name == "size");
		CilInstruction call = constructor.CilMethodBody!.Instructions.First(instruction => instruction.OpCode.Code is CilCode.Call);
		call.ReplaceWith(CilOpCodes.Stfld, size);
	}

	[Test]
	public async Task AStructureIsClearedBeforeItsPropertyIsUsed()
	{
		using RepairFixture game = RepairFixture.Create("""
			public struct Place
			{
				private int x; private int y;
				public int X { get { return x; } set { x = value + 1; } }
				public Place(int a, int b) : this() { X = a; y = b; }
				public int Sum() { return x + y; }
			}
			""", change: module =>
		{
			CilInstructionCollection code = RepairFixture.FindMethod(module, "Place", ".ctor").CilMethodBody!.Instructions;
			code.RemoveRange(0, 2);
		});

		await Assert.That(game.GetErrorCodes()).IsEquivalentTo(["CS0188"]).Because(game.Read("Place.cs"));
		IReadOnlyList<RepairChange> changes = game.Repair(new StructureRepair());

		using (Assert.Multiple())
		{
			await Assert.That(game.GetErrors()).IsEmpty();
			await Assert.That(game.Read("Place.cs").ReplaceLineEndings("\n")).Contains(")\n\t\t: this()\n");
			await Assert.That(changes.Single().Effect).IsEqualTo(RepairEffect.ClearsStructure);
			await Assert.That(changes.Single().Members.Single().Name).IsEqualTo(".ctor");
			await Assert.That(game.GetDifferentMethods(RepairFixture.RemoveClearing)).IsEmpty().Because("the rest of the constructor is as before");
		}
	}

	[Test]
	public async Task APlainBaseConstructorIsCalledWithDefaultValues()
	{
		using RepairFixture game = RepairFixture.Create(Bases, change: InlineBaseConstructor);
		game.Context.PlainTypes.Add("Part");

		await Assert.That(game.GetErrorCodes()).IsEquivalentTo(["CS7036"]);
		IReadOnlyList<RepairChange> changes = game.Repair(new BaseConstructorRepair());

		using (Assert.Multiple())
		{
			await Assert.That(game.GetErrors()).IsEmpty();
			await Assert.That(game.GetAddedLines("Knob.cs")).IsEquivalentTo([": base(default(int))"]);
			await Assert.That(game.Read("Knob.cs")).Contains("public int Speed = 5;").Because("the call comes behind the first values of the fields then");
			await Assert.That(changes.Single().Effect).IsEqualTo(RepairEffect.CallsBaseConstructor);
			await Assert.That(changes.Single().Members.Single().DeclaringType?.Name).IsEqualTo("Knob");
			await Assert.That(game.GetDifferentMethods(body => { if (body.Owner?.DeclaringType?.Name == "Knob") { RepairFixture.RemoveBaseCall(body); } })).IsEmpty().Because("the base constructor comes first, and its values are replaced");
		}
	}

	/// <summary>
	/// Such a constructor would run code with values that the game never gives it.
	/// </summary>
	[Test]
	public async Task AConstructorWithCodeDoesNotCallOneThatDoesMore()
	{
		using RepairFixture game = RepairFixture.Create(Bases, change: InlineBaseConstructor);
		string before = game.Read("Knob.cs");

		IReadOnlyList<RepairChange> changes = game.Repair(new BaseConstructorRepair());

		using (Assert.Multiple())
		{
			await Assert.That(changes).IsEmpty();
			await Assert.That(game.Read("Knob.cs")).IsEqualTo(before);
		}

		IReadOnlyList<RepairChange> emptied = game.Repair(new BaseConstructorRepair(), new EmptyBodyRepair());

		using (Assert.Multiple())
		{
			await Assert.That(game.GetErrors()).IsEmpty();
			await Assert.That(emptied.Single().Effect).IsEqualTo(RepairEffect.EmptiesBody);
			await Assert.That(game.Read("Knob.cs")).Contains(": base(default(int))").Because("C# wants the call also if nothing else is left");
			await Assert.That(game.Read("Knob.cs")).Contains("// \tthis.name = name;").Because(game.Read("Knob.cs"));
		}
	}

	[Test]
	public async Task AStubCallsAnyBaseConstructor()
	{
		using RepairFixture game = RepairFixture.Create(Bases, change: module =>
		{
			CilInstructionCollection code = RepairFixture.FindMethod(module, "Knob", ".ctor").CilMethodBody!.Instructions;
			code.Clear();
			code.Add(CilOpCodes.Ret);
		});
		game.Context.Stubs.Add("Knob");

		await Assert.That(game.GetErrorCodes()).IsEquivalentTo(["CS7036"]);
		IReadOnlyList<RepairChange> changes = game.Repair(new BaseConstructorRepair());

		using (Assert.Multiple())
		{
			await Assert.That(game.GetErrors()).IsEmpty();
			await Assert.That(changes.Single().Effect).IsEqualTo(RepairEffect.CallsBaseConstructor);
		}
	}

	[Test]
	public async Task ATypeWithoutAConstructorGetsOne()
	{
		using RepairFixture game = RepairFixture.Create("""
			public class Part { protected int size; protected Part(string name) { size = name.Length; } protected Part(int size, string name) { this.size = size; } }
			public abstract class Knob : Part { protected Knob() : base(1, "a") { } }
			public class Handle : Part { public Handle() : base("a") { } public int Turn() { return size; } }
			""", change: module =>
		{
			foreach (string name in new[] { "Knob", "Handle" })
			{
				TypeDefinition type = RepairFixture.FindType(module, name);
				type.Methods.Remove(type.Methods.Single(method => method.IsConstructor));
			}
		});

		await Assert.That(game.GetErrorCodes()).IsEquivalentTo(["CS1729"]);
		IReadOnlyList<RepairChange> changes = game.Repair(new BaseConstructorRepair());

		using (Assert.Multiple())
		{
			await Assert.That(game.GetErrors()).IsEmpty();
			await Assert.That(game.GetAddedLines("Knob.cs")).Contains("protected Knob()");
			await Assert.That(game.GetAddedLines("Handle.cs")).Contains("public Handle()");
			await Assert.That(game.GetAddedLines("Handle.cs")).Contains(": base(default(string))").Because("the plainest one is taken");
			await Assert.That(changes.Select(change => change.Effect).Distinct()).IsEquivalentTo([RepairEffect.AddsMember]);
			await Assert.That(game.GetDifferentMethods()).IsEmpty();
		}
	}

	/// <summary>
	/// The error is in the code of a constructor, which has nothing to do with its own base type.
	/// </summary>
	[Test]
	public async Task ACallInTheCodeOfAConstructorIsLeftAlone()
	{
		using RepairFixture game = RepairFixture.Create("""
			using UnityEngine;
			public class Door { public Box Box; public Door(int size) { Box = new Box(size); } }
			""", "namespace UnityEngine { public class Box { public Box(int size) { } } }", "namespace UnityEngine { public class Box { public Box(int size, string name) { } } }");
		game.Context.PlainTypes.Add("System.Object");

		await Assert.That(game.GetErrorCodes()).IsEquivalentTo(["CS7036"]);
		await Assert.That(game.Repair(new BaseConstructorRepair())).IsEmpty();
	}
}
