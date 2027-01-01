using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.UnityProjects.ProjectRepair.Compilation;
using AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;
using GenericParameter = AsmResolver.DotNet.GenericParameter;

namespace AssetRipper.Export.Tests.ProjectRepair.Repairs;

/// <summary>
/// Tests the repairs that declare something in another way: <see cref="MissingMemberRepair"/>, <see cref="ConstraintRepair"/>,
/// <see cref="ModifierRepair"/>, <see cref="PlayerTypeRepair"/> and <see cref="AnonymousTypeRepair"/>.
/// </summary>
internal class DeclarationRepairTests
{
	/// <summary>
	/// The library of the game lost the members that nothing calls, and so did the type that implements them.
	/// </summary>
	[Test]
	public async Task AMemberThatTheLinkerRemovedThrows()
	{
		using RepairFixture game = RepairFixture.Create("""
			using UnityEngine;
			public class Door : IConverter<int> { public string ToText(int value, Kind kind) { return "a"; } }
			""",
			"namespace UnityEngine { public enum Kind { A } public interface IConverter<T> { string ToText(T value, Kind kind); } }",
			"""
			namespace UnityEngine
			{
				public enum Kind { A }
				public interface INamed { string Name { get; set; } }
				public interface IConverter<T> : INamed
				{
					string ToText(T value, Kind kind);
					T Convert(object value, Kind kind);
					T Convert(object value, System.Type type);
					bool TryConvert<U>(string text, out U value, params T[] others);
					int this[T index, string name] { get; }
					event System.Action Changed;
				}
			}
			""");

		await Assert.That(game.GetErrorCodes()).IsEquivalentTo(["CS0535"]);
		IReadOnlyList<RepairChange> changes = game.Repair(new MissingMemberRepair());

		using (Assert.Multiple())
		{
			await Assert.That(game.GetErrors()).IsEmpty().Because(game.Read("Door.cs"));
			await Assert.That(changes.Count).IsEqualTo(6);
			await Assert.That(changes.Select(change => change.Effect).Distinct()).IsEquivalentTo([RepairEffect.AddsMember]);
			await Assert.That(game.GetRemovedLines("Door.cs")).IsEmpty();
			await Assert.That(game.GetAddedLines("Door.cs")).Contains("int global::UnityEngine.IConverter<int>.Convert(object value, global::System.Type type)");
			await Assert.That(game.GetAddedLines("Door.cs").Count(line => line.StartsWith("throw new global::System.NotImplementedException();", StringComparison.Ordinal))).IsEqualTo(8);
			await Assert.That(game.GetDifferentMethods()).IsEmpty();
		}
	}

	/// <summary>
	/// The game lost the information that the two methods belong to an indexer.
	/// </summary>
	/// <param name="hasProperty">Whether the metadata still has the property, but as one that is no indexer.</param>
	[Test]
	[Arguments(false)]
	[Arguments(true)]
	public async Task AMethodWithTheNameOfAnAccessorIsCalledByTheIndexer(bool hasProperty)
	{
		using RepairFixture game = RepairFixture.Create("""
			using System.Collections.Generic;
			using UnityEngine;
			public class Bag : IBag<string>
			{
				private object value;
				public object this[string key] { get { return value; } set { this.value = value; } }
				public static object Read(Bag bag) { return bag["a"]; }
			}
			""", "namespace UnityEngine { public interface IBag<T> { object this[T key] { get; set; } } }", change: module =>
		{
			TypeDefinition bag = RepairFixture.FindType(module, "Bag");
			bag.CustomAttributes.Clear();
			if (hasProperty)
			{
				bag.Properties.Single().Name = "KMJLBBAAIIN";
			}
			else
			{
				bag.Properties.Clear();
			}
		});

		await Assert.That(game.GetErrorCodes()).Contains("CS0470").Because(game.Read("Bag.cs"));
		IReadOnlyList<RepairChange> changes = game.Repair(new MissingMemberRepair());

		using (Assert.Multiple())
		{
			await Assert.That(game.GetErrors()).IsEmpty().Because(game.Read("Bag.cs"));
			await Assert.That(changes.Count).IsEqualTo(1);
			await Assert.That(game.GetRemovedLines("Bag.cs")).IsEmpty().Because("other code may call the methods");
			await Assert.That(game.GetAddedLines("Bag.cs")).Contains("return this.get_Item(key);");
			await Assert.That(changes.Single().Description).Contains("calls the member of the type");
			await Assert.That(game.GetAddedLines("Bag.cs")).Contains("this.set_Item(key, value);");
			await Assert.That(game.GetDifferentMethods()).IsEmpty();
		}
	}

	/// <summary>
	/// For C#, a method does not implement one of an interface if it is not public or returns another type.
	/// </summary>
	[Test]
	public async Task AnImplementationThatCSharpDoesNotSeeIsCalled()
	{
		using RepairFixture game = RepairFixture.Create("""
			using UnityEngine;
			public class Door : IDoor { public int Open(int angle) { return angle; } public string Get() { return "a"; } }
			""",
			"namespace UnityEngine { public interface IDoor { int Open(int angle); string Get(); } }",
			"namespace UnityEngine { public interface IDoor { int Open(int angle); object Get(); } }",
			module => RepairFixture.FindMethod(module, "Door", "Open").IsAssembly = true);

		await Assert.That(game.GetErrorCodes()).IsEquivalentTo(["CS0737", "CS0738"]);
		game.Repair(new MissingMemberRepair());

		using (Assert.Multiple())
		{
			await Assert.That(game.GetErrors()).IsEmpty();
			await Assert.That(game.GetAddedLines("Door.cs")).Contains("return this.Open(angle);");
			await Assert.That(game.GetAddedLines("Door.cs")).Contains("return this.Get();");
			await Assert.That(game.GetDifferentMethods()).IsEmpty();
		}
	}

	[Test]
	public async Task AMethodThatHidesAnAbstractOneIsItsOverride()
	{
		using RepairFixture game = RepairFixture.Create("""
			using UnityEngine;
			public class Door : Model
			{
				protected override int GetKey(int id) { return id; }
				public override int Size { get { return 3; } }
			}
			""",
			"namespace UnityEngine { public abstract class Model { protected internal abstract int GetKey(int id); public abstract int Size { get; } } }",
			"namespace UnityEngine { public abstract class Model { protected internal abstract int GetKey(int id); public abstract int Size { get; set; } protected abstract void Close(out int id); } }",
			module => RepairFixture.FindMethod(module, "Door", "GetKey").IsNewSlot = true);

		await Assert.That(game.GetErrorCodes()).IsEquivalentTo(["CS0534"]).Because(game.Read("Door.cs"));
		IReadOnlyList<RepairChange> changes = game.Repair(new MissingMemberRepair());

		using (Assert.Multiple())
		{
			await Assert.That(game.GetErrors()).IsEmpty().Because(game.Read("Door.cs"));
			await Assert.That(changes.Select(change => change.Effect).Order()).IsEquivalentTo([RepairEffect.SameCode, RepairEffect.AddsMember, RepairEffect.AddsMember]);
			await Assert.That(game.GetAddedLines("Door.cs")).Contains("protected override int GetKey(int id)");
			await Assert.That(game.GetAddedLines("Door.cs")).Contains("protected override void Close(out int id)");
			await Assert.That(game.GetDifferentMethods()).IsEmpty();
		}
	}

	/// <summary>
	/// A player does not keep the names in the list of interfaces.
	/// </summary>
	[Test]
	public async Task TheNamesOfATupleAreTheSameInTheInterface()
	{
		using RepairFixture game = RepairFixture.Create("""
			using UnityEngine;
			public class Bits : IRow<(int bit, bool set)> { public (int bit, bool set) Current { get { return (1, true); } } public int Get() { return Current.bit; } }
			public class Pair : Named { public override (int c, int d) Get() { return (1, 2); } }
			""",
			"namespace UnityEngine { public interface IRow<T> { T Current { get; } } public abstract class Named { public abstract (int c, int d) Get(); } }",
			"namespace UnityEngine { public interface IRow<T> { T Current { get; } } public abstract class Named { public abstract (int a, int b) Get(); } }",
			module => RepairFixture.FindType(module, "Bits").Interfaces.Single().CustomAttributes.Clear());

		await Assert.That(game.GetErrorCodes()).IsEquivalentTo(["CS8139", "CS8141"]).Because(game.Read("Bits.cs"));
		RepairChange[] changes = [.. game.Repair(new TupleNameRepair())];

		using (Assert.Multiple())
		{
			await Assert.That(game.GetErrorCodes()).IsEquivalentTo(["CS8139"]).Because("the game does not know the names of the editor");
			await Assert.That(changes.Length).IsEqualTo(1);
			await Assert.That(game.GetAddedLines("Bits.cs").Single()).Contains("IRow<(int bit, bool set)>");
		}
	}

	[Test]
	public async Task AnOperatorGetsItsOpposite()
	{
		using RepairFixture game = RepairFixture.Create("""
			public struct Mark
			{
				public int Value;
				public static bool operator ==(Mark a, Mark b) { return a.Value == b.Value; }
				public static bool operator !=(Mark a, Mark b) { return a.Value != b.Value; }
				public static bool operator <(Mark a, Mark b) { return a.Value < b.Value; }
				public static bool operator >(Mark a, Mark b) { return a.Value > b.Value; }
			}
			""", change: module =>
		{
			TypeDefinition mark = RepairFixture.FindType(module, "Mark");
			mark.Methods.Remove(RepairFixture.FindMethod(module, "Mark", "op_Inequality"));
			mark.Methods.Remove(RepairFixture.FindMethod(module, "Mark", "op_LessThan"));
		});

		await Assert.That(game.GetErrorCodes()).IsEquivalentTo(["CS0216"]);
		game.Repair(new MissingMemberRepair());

		using (Assert.Multiple())
		{
			await Assert.That(game.GetErrors()).IsEmpty();
			await Assert.That(game.GetAddedLines("Mark.cs")).Contains("return !(a == b);");
			await Assert.That(game.GetAddedLines("Mark.cs")).Contains("return b > a;");
			await Assert.That(game.GetDifferentMethods()).IsEmpty();
		}
	}

	/// <summary>
	/// The interface is one of the game, and nobody knows a member with this name.
	/// </summary>
	[Test]
	public async Task AMemberThatNobodyKnowsIsNotAdded()
	{
		using RepairFixture game = RepairFixture.Create("public interface IDoor { void Open(); } public class Door : IDoor { public void Open() { } }");
		CompilerMessage message = new("Assets/Scripts/Assembly-CSharp/Door.cs", 1, 14, "CS0535", "'Door' does not implement interface member 'IDoor.Close()'");

		using (Assert.Multiple())
		{
			await Assert.That(game.Try(new MissingMemberRepair(), message, "Door")).IsNull();
			await Assert.That(game.GetAddedLines("Door.cs")).IsEmpty();
		}
	}

	/// <summary>
	/// A new compiler only warns about a pointer to a structure with references. Those of the editors report CS0208.
	/// </summary>
	[Test]
	public async Task ATypeParameterWithAPointerIsUnmanaged()
	{
		using RepairFixture game = RepairFixture.Create("""
			using UnityEngine;
			public class Pool<T> where T : unmanaged, System.IDisposable
			{
				public unsafe T* First;
				public static int Get<U>() where U : unmanaged { return Native.Size<U>() + Native.Size<T>(); }
			}
			""", "namespace UnityEngine { public static class Native { public static int Size<T>() where T : unmanaged { return 1; } } }", change: module =>
		{
			TypeDefinition pool = RepairFixture.FindType(module, "Pool`1");
			foreach (GenericParameter parameter in pool.GenericParameters.Concat(pool.Methods.SelectMany(method => method.GenericParameters)))
			{
				parameter.CustomAttributes.Clear();
				foreach (GenericParameterConstraint constraint in parameter.Constraints.Where(c => c.Constraint?.Name != "IDisposable").ToList())
				{
					parameter.Constraints.Remove(constraint);
				}
			}
		});

		await Assert.That(game.Read("Pool.cs")).Contains("class Pool<T> where T : struct, IDisposable");
		await Assert.That(game.GetErrorCodes()).IsEquivalentTo(["CS8377"]);
		RepairChange? pointer = game.Try(new ConstraintRepair(), new("", 0, 0, "CS0208", "Cannot take the address of, get the size of, or declare a pointer to a managed type ('T')"), "T* First", "Pool.cs");
		game.Repair(new ConstraintRepair());

		using (Assert.Multiple())
		{
			await Assert.That(pointer).IsNotNull();
			await Assert.That(game.GetErrors()).IsEmpty();
			await Assert.That(game.Read("Pool.cs")).Contains("class Pool<T> where T : unmanaged, IDisposable");
			await Assert.That(game.Read("Pool.cs")).Contains("where U : unmanaged");
			await Assert.That(game.GetDifferentMethods()).IsEmpty();
		}
	}

	[Test]
	public async Task AClassWithAPointerToItIsLeftAlone()
	{
		using RepairFixture game = RepairFixture.Create("public class Buffer { } public class Door<T> where T : class { public T Value; }");
		CompilerMessage message = new("", 0, 0, "CS0208", "Cannot take the address of, get the size of, or declare a pointer to a managed type ('Buffer')");

		using (Assert.Multiple())
		{
			await Assert.That(game.Try(new ConstraintRepair(), message, "T Value")).IsNull();
			await Assert.That(game.Try(new ConstraintRepair(), message with { Text = "Cannot declare a pointer to a managed type ('T')" }, "T Value")).IsNull().Because("a class can never be unmanaged");
		}
	}

	[Test]
	public async Task ATypeIsAsVisibleAsTheMemberThatShowsIt()
	{
		using RepairFixture game = RepairFixture.Create("public class Door { public class Knob { } public Knob Get() { return null; } private class Hidden { } }", change: module => RepairFixture.FindType(module, "Knob").IsNestedPrivate = true);

		await Assert.That(game.GetErrorCodes()).IsEquivalentTo(["CS0050"]);
		game.Repair(new ModifierRepair());

		using (Assert.Multiple())
		{
			await Assert.That(game.GetErrors()).IsEmpty();
			await Assert.That(game.GetAddedLines("Door.cs")).IsEquivalentTo(["public class Knob"]);
			await Assert.That(game.GetRemovedLines("Door.cs")).IsEquivalentTo(["private class Knob"]);
		}
	}

	[Test]
	public async Task AFieldThatAMethodWritesIsNotReadOnly()
	{
		using RepairFixture game = RepairFixture.Create("[System.Serializable] public class Door { public int Speed; public static int Count; public int Fixed; public void Set() { Speed = 3; Count = 4; } }", change: module =>
		{
			foreach (FieldDefinition field in RepairFixture.FindType(module, "Door").Fields)
			{
				field.IsInitOnly = true;
			}
		});

		await Assert.That(game.GetErrorCodes()).IsEquivalentTo(["CS0191", "CS0198"]);
		game.Repair(new ModifierRepair());

		using (Assert.Multiple())
		{
			await Assert.That(game.GetErrors()).IsEmpty();
			await Assert.That(game.GetAddedLines("Door.cs")).IsEquivalentTo(["[global::System.NonSerialized]", "public int Speed;", "public static int Count;"]).Because("Unity would save the first one now");
			await Assert.That(game.GetDifferentMethods()).IsEmpty();
		}
	}

	/// <summary>
	/// Unity saves no private field without its attribute, so nothing has to say that.
	/// </summary>
	[Test]
	[Arguments("private int speed;", "private int speed;")]
	[Arguments("[UnityEngine.SerializeField] private int speed;", "[global::System.NonSerialized] private int speed;")]
	public async Task AFieldIsOnlyMarkedIfUnityWouldSaveIt(string field, string expected)
	{
		using RepairFixture game = RepairFixture.Create($"[System.Serializable] public class Door {{ {field} public int Set() {{ speed = 3; return speed; }} }}", "namespace UnityEngine { public class SerializeField : System.Attribute { } }",
			change: module => RepairFixture.FindType(module, "Door").Fields.Single().IsInitOnly = true);

		game.Repair(new ModifierRepair());

		using (Assert.Multiple())
		{
			await Assert.That(game.GetErrors()).IsEmpty();
			await Assert.That(string.Join(' ', game.GetAddedLines("Door.cs"))).IsEqualTo(expected);
		}
	}

	/// <summary>
	/// Unity never saves an object of a plain class, so the attribute would only hide the field from other programs that save objects.
	/// </summary>
	[Test]
	[Arguments("public class Door", "namespace UnityEngine { public class Object { } }", "public int Speed;")]
	[Arguments("public class Door : UnityEngine.Object", "namespace UnityEngine { public class Object { } }", "[global::System.NonSerialized] public int Speed;")]
	[Arguments("public class Door : UnityEngine.Behaviour", "namespace UnityEngine { public class Object { } public class Behaviour : Object { } }", "[global::System.NonSerialized] public int Speed;")]
	public async Task AFieldOfATypeThatUnityNeverSavesIsNotMarked(string type, string library, string expected)
	{
		using RepairFixture game = RepairFixture.Create($"{type} {{ public int Speed; public void Set() {{ Speed = 3; }} }}", library,
			change: module => RepairFixture.FindType(module, "Door").Fields.Single().IsInitOnly = true);

		await Assert.That(game.GetErrorCodes()).IsEquivalentTo(["CS0191"]);
		game.Repair(new ModifierRepair());

		using (Assert.Multiple())
		{
			await Assert.That(game.GetErrors()).IsEmpty();
			await Assert.That(string.Join(' ', game.GetAddedLines("Door.cs"))).IsEqualTo(expected);
		}
	}

	[Test]
	public async Task WhatUsesSomethingObsoleteIsObsolete()
	{
		using RepairFixture game = RepairFixture.Create("""
			using UnityEngine;
			public class Door { public bool Here { get { return Device.Present; } } public bool Open() { return Device.Present; } public int Size() { return 1; } }
			""",
			"namespace UnityEngine { public static class Device { public static bool Present; } }",
			"namespace UnityEngine { public static class Device { [System.Obsolete(\"Use another one.\", true)] public static bool Present; } }");

		await Assert.That(game.GetErrorCodes()).IsEquivalentTo(["CS0619"]);
		game.Repair(new ModifierRepair());

		using (Assert.Multiple())
		{
			await Assert.That(game.GetErrors()).IsEmpty();
			await Assert.That(game.GetAddedLines("Door.cs")).IsEquivalentTo(["[global::System.Obsolete]", "[global::System.Obsolete]"]);
			await Assert.That(game.GetDifferentMethods()).IsEmpty();
		}
	}

	/// <summary>
	/// The base type of the editor does not have the method. If the base type is a script, something else is wrong.
	/// </summary>
	[Test]
	public async Task OnlyAnOverrideOfTheEngineCanGo()
	{
		const string source = "using UnityEngine; public class Lamp : Graphic { public override void Rebuild() { } } public abstract class Part { public virtual void Turn() { } } public class Knob : Part { public override void Turn() { } }";
		using RepairFixture game = RepairFixture.Create(source, "namespace UnityEngine { public class Graphic { public virtual void Rebuild() { } } }", "namespace UnityEngine { public class Graphic { public virtual void Rebuild(int kind) { } } }");
		CompilerMessage message = new("", 0, 0, "CS0115", "'Knob.Turn()': no suitable method found to override");

		await Assert.That(game.GetErrorCodes()).IsEquivalentTo(["CS0115"]);
		await Assert.That(game.Try(new ModifierRepair(), message, "Turn", "Knob.cs")).IsNull();
		game.Repair(new ModifierRepair());

		using (Assert.Multiple())
		{
			await Assert.That(game.GetErrors()).IsEmpty();
			await Assert.That(game.GetAddedLines("Lamp.cs")).IsEquivalentTo(["public virtual void Rebuild()"]);
			await Assert.That(game.GetDifferentMethods()).IsEmpty();
		}
	}

	[Test]
	public async Task UnsafeCodeIsAllowedInTheRightFile()
	{
		const string definition = "Assets/Scripts/Assembly-CSharp/Assembly-CSharp.asmdef";
		using RepairFixture game = RepairFixture.Create("public class Door { }");
		ScriptAssembly own = game.Context.Project.Assemblies[0] with { AllowsUnsafeCode = false };
		game.Context.Project = game.Context.Project with { Assemblies = [own] };
		game.Files.WriteText("ProjectSettings/ProjectSettings.asset", "PlayerSettings:\n  allowUnsafeCode: 0\n  scriptingBackend: {}\n");
		game.Files.WriteText(definition, "{ \"name\": \"Assembly-CSharp\", \"allowUnsafeCode\": false }");
		CompilerMessage message = new("", 0, 0, "CS0227", "Unsafe code may only appear if compiling with /unsafe");

		RepairChange? settings = game.Try(new ModifierRepair(), message, "Door");
		game.Context.Project = game.Context.Project with { Assemblies = [own with { DefinitionFile = definition }] };
		RepairChange? assembly = game.Try(new ModifierRepair(), message, "Door");
		game.Context.Project = game.Context.Project with { Assemblies = [own with { AllowsUnsafeCode = true }] };

		using (Assert.Multiple())
		{
			await Assert.That(settings).IsNotNull();
			await Assert.That(game.Files.ReadText("ProjectSettings/ProjectSettings.asset")).IsEqualTo("PlayerSettings:\n  allowUnsafeCode: 1\n  scriptingBackend: {}\n");
			await Assert.That(assembly).IsNotNull();
			await Assert.That(game.Files.ReadText(definition)).Contains("\"allowUnsafeCode\": true");
			await Assert.That(game.Try(new ModifierRepair(), message, "Door")).IsNull().Because("it is allowed already");
		}
	}

	[Test]
	public async Task ABaseTypeOfThePlayerGoes()
	{
		using RepairFixture game = RepairFixture.Create("public class Device : UnityEngine.__Il2CppComObject { public int Size() { return 1; } } public class Other : UnityEngine.Plain { }",
			"namespace UnityEngine { public class __Il2CppComObject { } public class Plain { } }", "namespace UnityEngine { public class Plain { } }");

		await Assert.That(game.GetErrorCodes()).IsEquivalentTo(["CS0246"]);
		game.Repair(new PlayerTypeRepair());

		using (Assert.Multiple())
		{
			await Assert.That(game.GetErrors()).IsEmpty();
			await Assert.That(game.GetAddedLines("Device.cs")).Contains("public class Device");
			await Assert.That(game.Try(new PlayerTypeRepair(), new CompilerMessage("", 0, 0, "CS0246", "'Plain'"), "Plain", "Other.cs")).IsNull();
		}
	}

	/// <summary>
	/// The class that the compiler made for the lambda is a normal class for the decompiler if the method around it has no code.
	/// </summary>
	[Test]
	public async Task AnAnonymousTypeInADeclarationIsAnObject()
	{
		using RepairFixture game = RepairFixture.Create("""
			using System;
			public class Door { public Func<object> Open(int angle) { var data = new { Angle = angle }; return () => data; } }
			""", change: module =>
		{
			CilInstructionCollection code = RepairFixture.FindMethod(module, "Door", "Open").CilMethodBody!.Instructions;
			code.Clear();
			code.Add(CilOpCodes.Ldnull);
			code.Add(CilOpCodes.Ret);
			// An obfuscator renames such a class, and then the decompiler does not know it any more.
			TypeDefinition closure = RepairFixture.FindType(module, "Door").NestedTypes.Single();
			closure.Name = "Closure";
			closure.CustomAttributes.Clear();
		});

		await Assert.That(game.GetErrorCodes()).IsEquivalentTo(["CS0246"]).Because(game.Read("Door.cs"));
		IReadOnlyList<RepairChange> changes = game.Repair(new TypeNameRepair(), new AnonymousTypeRepair());

		using (Assert.Multiple())
		{
			await Assert.That(game.GetErrors()).IsEmpty();
			await Assert.That(game.GetAddedLines("Door.cs")).IsEquivalentTo(["public object data;"]);
			await Assert.That(changes.Count).IsEqualTo(1);
		}
	}
}
