using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;
using ICSharpCode.Decompiler.CSharp.Syntax;

namespace AssetRipper.Export.Tests.ProjectRepair.Repairs;

/// <summary>
/// Tests the repairs that write the same code in another way: <see cref="ArgumentCastRepair"/>, <see cref="ExtensionCallRepair"/>,
/// <see cref="CastRepair"/>, <see cref="CreateInstanceRepair"/> and <see cref="VariableRepair"/>.
/// </summary>
internal class SpellingRepairTests
{
	private const string Empty = "namespace UnityEngine { public class Component { } }";

	[Test]
	public async Task AnAmbiguousNullIsCastToTheTypeOfTheParameter()
	{
		using RepairFixture game = RepairFixture.Create("""
			using UnityEngine;
			public class Door
			{
				public Map First = new Map(null);
				public int Open() { Map one = new Map(null); Map two = new Map(null); return one.Size + two.Size; }
			}
			""",
			"namespace UnityEngine { public interface IOrder { } public class Map { public int Size; public Map(IOrder order) { } } }",
			"namespace UnityEngine { public interface IOrder { } public interface IPairs { } public class Map { public int Size; public Map(IOrder order) { } public Map(IPairs pairs) { } } }");

		await Assert.That(game.GetErrorCodes()).IsEquivalentTo(["CS0121"]);
		IReadOnlyList<RepairChange> changes = game.Repair(new ExtensionCallRepair(), new ArgumentCastRepair());

		using (Assert.Multiple())
		{
			await Assert.That(game.GetErrors()).IsEmpty();
			await Assert.That(game.GetAddedLines("Door.cs")).IsEquivalentTo(
			[
				"public Map First = new Map((global::UnityEngine.IOrder)null);",
				"Map map = new Map((global::UnityEngine.IOrder)null);",
				"Map map2 = new Map((global::UnityEngine.IOrder)null);",
			]);
			await Assert.That(changes.Count).IsEqualTo(2).Because("one is enough for a member with two such calls");
			await Assert.That(changes.SelectMany(change => change.Members).Select(member => member.Name)).IsEquivalentTo(["First", "Open"]);
			await Assert.That(game.GetDifferentMethods()).IsEmpty();
		}
	}

	[Test]
	public async Task AFunctionIsCastToTheRightDelegate()
	{
		using RepairFixture game = RepairFixture.Create("""
			using UnityEngine;
			public class Door { public void Open() { Runner.Run(() => throw null); } }
			""",
			"namespace UnityEngine { public static class Runner { public static void Run(System.Func<int> work) { } } }",
			"namespace UnityEngine { public static class Runner { public static void Run(System.Func<int> work) { } public static void Run(System.Func<string> work) { } } }");

		await Assert.That(game.GetErrorCodes()).IsEquivalentTo(["CS0121"]);
		game.Repair(new ExtensionCallRepair(), new ArgumentCastRepair());

		using (Assert.Multiple())
		{
			await Assert.That(game.GetErrors()).IsEmpty();
			await Assert.That(game.Read("Door.cs")).Contains("Runner.Run((global::System.Func<int>)(() =>");
		}
	}

	/// <summary>
	/// The game has the text and the texture, so <c>null</c> alone does not say through which conversion it goes.
	/// </summary>
	[Test]
	public async Task AConversionThatTheSourceDoesNotShowIsWritten()
	{
		using RepairFixture game = RepairFixture.Create("""
			using UnityEngine;
			public class Door { public void Open() { Screen.SetTarget((Texture)null); } }
			""",
			"namespace UnityEngine { public class Texture { } public struct Target { public static implicit operator Target(Texture texture) { return default; } } public static class Screen { public static void SetTarget(Target target) { } } }",
			"namespace UnityEngine { public class Texture { } public struct Target { public static implicit operator Target(Texture texture) { return default; } public static implicit operator Target(string name) { return default; } } public static class Screen { public static void SetTarget(Target target) { } } }");

		await Assert.That(game.Read("Door.cs")).Contains("Screen.SetTarget(null);");
		await Assert.That(game.GetErrors().Count).IsEqualTo(1);
		IReadOnlyList<RepairChange> changes = game.Repair(new ExtensionCallRepair(), new ArgumentCastRepair());

		using (Assert.Multiple())
		{
			await Assert.That(game.GetErrors()).IsEmpty();
			await Assert.That(game.GetAddedLines("Door.cs")).IsEquivalentTo(["Screen.SetTarget((global::UnityEngine.Target)(global::UnityEngine.Texture)null);"]);
			await Assert.That(changes.Count).IsEqualTo(1);
			await Assert.That(game.GetDifferentMethods()).IsEmpty();
		}
	}

	[Test]
	public async Task TheOperandsOfAnOperatorAreCastToItsTypes()
	{
		const string vectors = """
			namespace UnityEngine
			{
				public struct Vector3 { public float x; public Vector3(float x) { this.x = x; } THREE }
				public struct Vector4 { public float x; public static implicit operator Vector4(Vector3 v) { return default; } public static Vector4 operator -(Vector4 a, Vector4 b) { return a; } FOUR }
			}
			""";
		using RepairFixture game = RepairFixture.Create("""
			using UnityEngine;
			public class Door { public float Open(Vector4 a, float x) { return (a - new Vector3(x)).x; } }
			""",
			vectors.Replace("THREE", "").Replace("FOUR", ""),
			vectors.Replace("THREE", "public static Vector3 operator -(Vector3 a, Vector3 b) { return a; }").Replace("FOUR", "public static implicit operator Vector3(Vector4 v) { return default; }"));

		// The compilers of the editors report CS0034 here.
		await Assert.That(game.GetErrorCodes()).IsEquivalentTo(["CS9342"]);
		await Assert.That(new ArgumentCastRepair().Handles("CS0034")).IsTrue();
		game.Repair(new ExtensionCallRepair(), new ArgumentCastRepair());

		using (Assert.Multiple())
		{
			await Assert.That(game.GetErrors()).IsEmpty();
			await Assert.That(game.GetAddedLines("Door.cs")).IsEquivalentTo(["return (a - (global::UnityEngine.Vector4)new Vector3(x)).x;"]);
			await Assert.That(game.GetDifferentMethods()).IsEmpty();
		}
	}

	[Test]
	public async Task AnExtensionMethodThatTwoClassesHaveIsCalledWithItsClass()
	{
		using RepairFixture game = RepairFixture.Create("""
			using Game.Tools;
			using UnityEngine;
			namespace Game.Tools { public static class DoorExtensions { public static int Open(this Component door, int angle) { return angle; } } }
			public class Door { public int Use(Component c) { return c.Open(5) + c.Open(6); } }
			""", Empty, "namespace UnityEngine { public class Component { } public static class ComponentExtensions { public static int Open(this Component door, int angle) { return 0; } } }");

		await Assert.That(game.GetErrorCodes()).IsEquivalentTo(["CS0121"]);
		IReadOnlyList<RepairChange> onlyCasts = game.Repair(new ArgumentCastRepair());
		await Assert.That(onlyCasts).IsEmpty().Because("the arguments have the right types already");
		IReadOnlyList<RepairChange> changes = game.Repair(new ExtensionCallRepair(), new ArgumentCastRepair());

		using (Assert.Multiple())
		{
			await Assert.That(game.GetErrors()).IsEmpty();
			await Assert.That(game.GetAddedLines("Door.cs")).IsEquivalentTo(["return global::Game.Tools.DoorExtensions.Open(c, 5) + global::Game.Tools.DoorExtensions.Open(c, 6);"]);
			await Assert.That(changes.Count).IsEqualTo(1);
			await Assert.That(game.GetDifferentMethods()).IsEmpty();
		}
	}

	/// <summary>
	/// The type of the editor has a method that the game does not have, and C# takes it without a word.
	/// </summary>
	[Test]
	public async Task AnExtensionMethodThatTheEditorHidesIsCalledWithItsClass()
	{
		using RepairFixture game = RepairFixture.Create("""
			using Game.Tools;
			using UnityEngine;
			namespace Game.Tools { public static class DoorExtensions { public static int Open(this Component door, int angle) { return angle; } public static int Close(this Component door) { return 1; } } }
			public class Door { public int Use(Component c) { return c.Open(5) + c.Close(); } }
			""", Empty, "namespace UnityEngine { public class Base { public int Open(int angle) { return 0; } } public class Component : Base { private int Close() { return 2; } } }");

		await Assert.That(game.GetErrors()).IsEmpty();
		await Assert.That(game.GetDifferentMethods().Single()).Contains("Door::Use");
		IReadOnlyList<RepairChange> changes = game.Clarify("Door.cs", new ExtensionCallRepair());

		using (Assert.Multiple())
		{
			await Assert.That(game.GetAddedLines("Door.cs")).IsEquivalentTo(["return global::Game.Tools.DoorExtensions.Open(c, 5) + c.Close();"]);
			await Assert.That(changes.Count).IsEqualTo(1);
			await Assert.That(game.GetErrors()).IsEmpty();
			await Assert.That(game.GetDifferentMethods()).IsEmpty();
		}
	}

	/// <summary>
	/// The decompiler writes the instruction that changes the sign as a subtraction, which gives another zero.
	/// </summary>
	[Test]
	public async Task ANegatedNumberIsNoSubtraction()
	{
		using RepairFixture game = RepairFixture.Create("public class Door { public float Flip(float x, float y) { return -x + (0f - y); } public double Turn(double x) { return 0 - x; } }", isMonoGame: true);

		await Assert.That(game.Read("Door.cs")).Contains("0f - x + (0f - y)");
		await Assert.That(game.GetDifferentMethods().Single()).Contains("Door::Flip");
		IReadOnlyList<RepairChange> changes = game.Clarify("Door.cs", new NegatedNumberRepair());

		using (Assert.Multiple())
		{
			await Assert.That(changes.Single().Members.Single().Name).IsEqualTo("Flip").Because("the other method really subtracts");
			await Assert.That(game.GetAddedLines("Door.cs")).IsEquivalentTo(["return -x + (0f - y);"]);
			await Assert.That(game.GetDifferentMethods()).IsEmpty();
		}
	}

	/// <summary>
	/// The class has two methods that fit, so its name does not help, but the type of the argument does.
	/// </summary>
	[Test]
	public async Task TheArgumentsOfAnExtensionMethodCountFromTheSecondParameter()
	{
		using RepairFixture game = RepairFixture.Create("""
			using UnityEngine;
			public class Door { public void Use(Component c) { c.Open(null); } }
			""",
			"namespace UnityEngine { public class Component { } public interface IOrder { } public static class E { public static void Open(this Component c, IOrder order) { } } }",
			"namespace UnityEngine { public class Component { } public interface IOrder { } public interface IPairs { } public static class E { public static void Open(this Component c, IOrder order) { } public static void Open(this Component c, IPairs pairs) { } } }");

		await Assert.That(game.GetErrorCodes()).IsEquivalentTo(["CS0121"]);
		await Assert.That(game.Repair(new ExtensionCallRepair())).IsEmpty().Because("the class has both methods");
		game.Repair(new ExtensionCallRepair(), new ArgumentCastRepair());

		using (Assert.Multiple())
		{
			await Assert.That(game.GetErrors()).IsEmpty();
			await Assert.That(game.GetAddedLines("Door.cs")).IsEquivalentTo(["c.Open((global::UnityEngine.IOrder)null);"]);
			await Assert.That(game.GetDifferentMethods()).IsEmpty();
		}
	}

	/// <summary>
	/// The method of the editor returns a less exact type than the one of the game.
	/// </summary>
	[Test]
	public async Task AStoredValueIsCastToTheTypeOfItsPlace()
	{
		const string library = "namespace UnityEngine { public class Part { } public class Knob : Part { public int Size; } public static class Factory { public static TYPE Create() { return new Knob(); } } }";
		using RepairFixture game = RepairFixture.Create("""
			using UnityEngine;
			public class Door
			{
				public Knob Field;
				public Knob Get(bool isNew) { return isNew ? Factory.Create() : Field; }
				public void Set() { Field = Factory.Create(); }
			}
			""", library.Replace("TYPE", "Knob"), library.Replace("TYPE", "Part"));

		await Assert.That(game.GetErrorCodes()).IsEquivalentTo(["CS0266"]);
		IReadOnlyList<RepairChange> changes = game.Repair(new TypeArgumentRepair(), new CastRepair());

		using (Assert.Multiple())
		{
			await Assert.That(game.GetErrors()).IsEmpty().Because(game.Read("Door.cs"));
			await Assert.That(game.GetAddedLines("Door.cs")).Contains("Field = (global::UnityEngine.Knob)Factory.Create();");
			await Assert.That(changes.Count).IsEqualTo(2);
		}
	}

	/// <summary>
	/// The message says that a cast exists, but it would call an operator that the game does not call.
	/// </summary>
	[Test]
	public async Task AConversionBetweenStructuresThatTheGameDoesNotHaveIsNotWritten()
	{
		const string library = "namespace UnityEngine { public struct Vector3 { public float x; } public struct Vector4 { public float x; public static explicit operator Vector3(Vector4 v) { return default; } } public static class Factory { public static TYPE Create() { return default; } } }";
		using RepairFixture game = RepairFixture.Create("using UnityEngine; public class Door { public Vector3 Field; public void Set() { Field = Factory.Create(); } }",
			library.Replace("TYPE", "Vector3"), library.Replace("TYPE", "Vector4"));
		string before = game.Read("Door.cs");

		await Assert.That(game.GetErrorCodes()).IsEquivalentTo(["CS0266"]);
		IReadOnlyList<RepairChange> changes = game.Repair(ScriptRepairs.All.Where(repair => repair.Level is RepairLevel.Spelling));

		using (Assert.Multiple())
		{
			await Assert.That(changes).IsEmpty();
			await Assert.That(game.Read("Door.cs")).IsEqualTo(before);
		}
	}

	/// <summary>
	/// The code passes the object as a <c>Part</c>, so the compiler would choose <c>Copy&lt;Part&gt;</c>.
	/// </summary>
	[Test]
	public async Task ACallSaysItsTypeArgumentsIfTheCompilerFindsOthers()
	{
		using RepairFixture game = RepairFixture.Create("""
			public class Part { }
			public class Knob : Part { public int Size; }
			public class Door
			{
				public static T Copy<T>(T original) where T : Part { return original; }
				public Knob Get(Part part) { return Copy((Knob)part); }
			}
			""", change: module =>
		{
			CilInstructionCollection code = RepairFixture.FindMethod(module, "Door", "Get").CilMethodBody!.Instructions;
			code.Remove(code.Single(instruction => instruction.OpCode.Code is CilCode.Castclass));
		});
		game.Rewrite("Door.cs", tree =>
		{
			CastExpression cast = tree.Descendants.OfType<CastExpression>().Single();
			cast.ReplaceWith(cast.Expression.Detach());
		});

		await Assert.That(game.GetErrorCodes()).IsEquivalentTo(["CS0266"]);
		game.Repair(new TypeArgumentRepair(), new ExtensionCallRepair(), new ArgumentCastRepair(), new CastRepair());

		using (Assert.Multiple())
		{
			await Assert.That(game.GetErrors()).IsEmpty();
			await Assert.That(game.GetAddedLines("Door.cs")).IsEquivalentTo(["return Copy<global::Knob>((global::Knob)part);"]);
			await Assert.That(game.GetDifferentMethods().Single()).Contains("Undecided: Part is used as Knob").Because("the cast is all that is new, and the code of the game is no valid IL without it");
		}
	}

	/// <summary>
	/// IL can ask if an object is of a class that it can never be.
	/// </summary>
	[Test]
	public async Task AnImpossibleQuestionGoesThroughObject()
	{
		using RepairFixture game = RepairFixture.Create("""
			public class Sequence { }
			public class Info { public int Size; }
			public class Door
			{
				public Info Get(Sequence sequence) { object instance = sequence; if (instance is Info) { return new Info(); } return instance as Info; }
			}
			""");

		await Assert.That(game.GetErrorCodes()).Contains("CS0039");
		game.Repair(new CastRepair());

		using (Assert.Multiple())
		{
			await Assert.That(game.GetErrors()).IsEmpty();
			await Assert.That(game.Read("Door.cs")).Contains("((object)sequence) as Info");
			await Assert.That(game.Read("Door.cs")).Contains("((object)sequence) is Info").Because("the compiler would leave the question out, without an error");
			await Assert.That(game.GetDifferentMethods()).IsEmpty();
		}
	}

	/// <summary>
	/// The object is never put into a box, because nothing would come out of it.
	/// </summary>
	[Test]
	public async Task AStructureIsNotCastToAnotherOne()
	{
		using RepairFixture game = RepairFixture.Create("""
			public struct Mile { public int Value; }
			public struct Yard { public int Value; }
			public class Door { public static Mile Convert(Yard yard) { return default; } public Mile Get(Yard yard) { return Convert(yard); } }
			""", change: module =>
		{
			MethodDefinition get = RepairFixture.FindMethod(module, "Door", "Get");
			get.CilMethodBody!.Instructions.RemoveAt(1);
		});
		string before = game.Read("Door.cs");

		await Assert.That(game.GetErrorCodes()).IsEquivalentTo(["CS0030"]);
		IReadOnlyList<RepairChange> changes = game.Repair(new CastRepair());

		using (Assert.Multiple())
		{
			await Assert.That(changes).IsEmpty();
			await Assert.That(game.Read("Door.cs")).IsEqualTo(before);
		}
	}

	[Test]
	public async Task AnObjectOfATypeParameterIsCreatedByTheActivator()
	{
		using RepairFixture game = RepairFixture.Create("""
			public interface IEntry { int Key { get; set; } string Name { get; set; } }
			public class Door
			{
				public static T Create<T>(int key) where T : IEntry, new() { T item = new T { Key = key, Name = "a" }; return item; }
			}
			""", change: module => RepairFixture.FindMethod(module, "Door", "Create").GenericParameters[0].Attributes = default);

		await Assert.That(game.GetErrorCodes()).IsEquivalentTo(["CS0304"]).Because(game.Read("Door.cs"));
		game.Repair(new CreateInstanceRepair());

		using (Assert.Multiple())
		{
			await Assert.That(game.GetErrors()).IsEmpty();
			await Assert.That(game.Read("Door.cs")).Contains("global::System.Activator.CreateInstance<T>();");
			await Assert.That(game.GetDifferentMethods()).IsEmpty();
		}
	}

	[Test]
	public async Task AVariableStartsWithItsDefaultValue()
	{
		using RepairFixture game = RepairFixture.Create("""
			public struct Data { public int A; public int B; }
			public class Door { public Data Get(int a) { Data data = default; data.A = a; return data; } }
			""", change: module => RemoveInitialization(RepairFixture.FindMethod(module, "Door", "Get")));
		game.Rewrite("Door.cs", tree => tree.Descendants.OfType<VariableInitializer>().Single().Initializer = null);

		await Assert.That(game.GetErrorCodes()).IsEquivalentTo(["CS0165"]).Because(game.Read("Door.cs"));
		IReadOnlyList<RepairChange> changes = game.Repair(new VariableRepair());

		using (Assert.Multiple())
		{
			await Assert.That(game.GetErrors()).IsEmpty();
			await Assert.That(game.GetAddedLines("Door.cs")).IsEquivalentTo(["Data result = default;"]);
			await Assert.That(changes.Count).IsEqualTo(1);
			await Assert.That(game.GetDifferentMethods()).IsEmpty();
		}
	}

	/// <summary>
	/// The decompiler writes the values into the first list and forgets the variables, which the second list needs too. With default values
	/// it would compile, but the second list would have two empty inputs. The first list can also become the first value of its field.
	/// </summary>
	[Test]
	[Arguments("")]
	[Arguments("int count = 3; if (Simple.Length > count) { count = 4; } Count = count;")]
	public async Task AVariableThatTheDecompilerForgotGetsItsValueAgain(string more)
	{
		using RepairFixture game = RepairFixture.Create("""
			public struct Input { public int Slot; public string Text; }
			public class Node
			{
				public static readonly Input[] Simple;
				public static readonly Input[] Advanced; public static readonly int Count;
				static Node()
				{
					Input[] simple = new Input[2];
					Input left = default; left.Text = "Left"; simple[0] = left;
					Input right = default; right.Slot = -2; right.Text = "Right"; simple[1] = right;
					Simple = simple;
					Advanced = new Input[] { left, right, new Input { Text = "If" } };
					MORE
				}
			}
			""".Replace("MORE", more, StringComparison.Ordinal));

		await Assert.That(game.GetErrorCodes()).IsEquivalentTo(["CS0165"]).Because(game.Read("Node.cs"));
		IReadOnlyList<RepairChange> changes = game.Repair(new VariableRepair());

		using (Assert.Multiple())
		{
			await Assert.That(game.GetErrors()).IsEmpty();
			await Assert.That(changes.Count).IsEqualTo(2);
			await Assert.That(game.GetDifferentMethods()).IsEmpty().Because(game.Read("Node.cs"));
		}
	}

	/// <summary>
	/// The object is created once in the game, so writing its value a second time would make another object.
	/// </summary>
	[Test]
	public async Task AnObjectIsNotCreatedASecondTime()
	{
		using RepairFixture game = RepairFixture.Create("""
			public class Input { public int Slot; }
			public class Node
			{
				public static readonly Input[] Simple;
				public static readonly Input[] Advanced;
				static Node()
				{
					Input[] simple = new Input[2];
					Input left = new Input(); left.Slot = 1; simple[0] = left;
					Input right = new Input(); right.Slot = 2; simple[1] = right;
					Simple = simple;
					Advanced = new Input[] { left, right };
				}
			}
			""");
		string before = game.Read("Node.cs");
		string[] errors = [.. game.GetErrorCodes()];

		game.Repair(new VariableRepair());

		using (Assert.Multiple())
		{
			await Assert.That(errors).IsEquivalentTo(["CS0165"]).Because(before);
			await Assert.That(game.Read("Node.cs")).IsEqualTo(before);
		}
	}

	/// <summary>
	/// The variable keeps the value of the round before, which <c>= default</c> inside of the loop would clear.
	/// </summary>
	[Test]
	public async Task AVariableInALoopIsClearedInFrontOfIt()
	{
		using RepairFixture game = RepairFixture.Create("""
			public struct Data { public int A; public int B; }
			public class Door
			{
				public static void Use(Data data) { }
				public void Get(int a) { while (a > 0) { Data data = default; if (a == 2) { data.A = a; } Use(data); a--; } }
			}
			""", change: module => RemoveInitialization(RepairFixture.FindMethod(module, "Door", "Get")));
		string before = game.Read("Door.cs");
		game.Rewrite("Door.cs", tree =>
		{
			VariableDeclarationStatement declaration = tree.Descendants.OfType<VariableDeclarationStatement>().Single();
			declaration.Variables.Single().Initializer = null;
			declaration.Remove();
			BlockStatement loop = (BlockStatement)tree.Descendants.OfType<WhileStatement>().Single().EmbeddedStatement;
			loop.Statements.InsertBefore(loop.Statements.First(), declaration);
		});

		await Assert.That(game.GetErrorCodes()).IsEquivalentTo(["CS0165"]).Because(game.Read("Door.cs"));
		game.Repair(new VariableRepair());

		using (Assert.Multiple())
		{
			await Assert.That(game.GetErrors()).IsEmpty();
			await Assert.That(game.Read("Door.cs")).IsEqualTo(before).Because("this is where the decompiler declares it too");
			await Assert.That(game.GetDifferentMethods().Single()).Contains("EquivalentOnSomePaths: only 16 rounds").Because("nothing can be proven for all rounds");
		}
	}

	/// <summary>
	/// C# wants a value before the method ends or reads it.
	/// </summary>
	[Test]
	public async Task AnOutParameterStartsWithItsDefaultValue()
	{
		using RepairFixture game = RepairFixture.Create("public class Door { public bool Get(int a, out int b) { b = 0; if (a > 2) { b = a; } return a > 2; } }");
		game.Rewrite("Door.cs", tree => tree.Descendants.OfType<ExpressionStatement>().First().Remove());

		await Assert.That(game.GetErrorCodes()).IsEquivalentTo(["CS0177"]);
		game.Repair(new VariableRepair());

		using (Assert.Multiple())
		{
			await Assert.That(game.GetErrors()).IsEmpty();
			await Assert.That(game.GetAddedLines("Door.cs")).IsEquivalentTo(["b = default;"]);
			await Assert.That(game.GetDifferentMethods()).IsEmpty();
		}
	}

	[Test]
	public async Task AReferenceThatCanOnlyBeReadSaysSo()
	{
		const string pose = "namespace UnityEngine { public struct Rotation { public float x; public float y; } public class Pose { private Rotation rotation; public ref MODIFIER Rotation Rotation { get { return ref rotation; } } } }";
		using RepairFixture game = RepairFixture.Create("""
			using UnityEngine;
			public class Door { public float Get(Pose pose) { ref Rotation rotation = ref pose.Rotation; return rotation.x + rotation.y; } }
			""", pose.Replace("MODIFIER", ""), pose.Replace("MODIFIER", "readonly"));

		await Assert.That(game.GetErrorCodes()).IsEquivalentTo(["CS8329"]);
		game.Repair(new VariableRepair());

		using (Assert.Multiple())
		{
			await Assert.That(game.GetErrors()).IsEmpty();
			await Assert.That(game.GetAddedLines("Door.cs").Single()).StartsWith("ref readonly Rotation rotation = ref pose.Rotation;");
			await Assert.That(game.GetDifferentMethods()).IsEmpty();
		}
	}

	private static void RemoveInitialization(MethodDefinition method)
	{
		CilInstructionCollection code = method.CilMethodBody!.Instructions;
		int index = code.ToList().FindIndex(instruction => instruction.OpCode.Code is CilCode.Initobj);
		code[index].ReplaceWithNop();
		code[index - 1].ReplaceWithNop();
	}
}
