using AssetRipper.Export.UnityProjects.ProjectRepair.Compilation;
using AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;

namespace AssetRipper.Export.Tests.ProjectRepair.Repairs;

/// <summary>
/// Places that look like the ones that a repair is for, but where it would do harm or no good. Nothing may change there.
/// </summary>
internal class SimilarPlaceTests
{
	private const string Script = """
		using System;
		public interface IEntry { int Key { get; set; } }
		public class Part { }
		public class Knob : Part { }
		public struct Place
		{
			public int X;
			public int Y;
			public Place(int x, int y) { X = x; Y = y; }
			public Place(int x) : this(x, 0) { }
			public void Move() { X++; }
		}
		public class Door
		{
			public const int Limit = 3;
			public Part Normal;
			public Door(int size) { Normal = new Part(); }
			public static void Use<T>(T entry) where T : IEntry { }
			public static void Create<T>(int key) where T : IEntry, new() { Use(new T { Key = key }); }
			public static T Make<T>() where T : Part { return null; }
			public Knob Get() { return Make<Knob>(); }
			public int Count(int start) { int count = start; count += 2; return count * count; }
			public bool Is(string text) { return text is IComparable; }
		}
		""";

	[Test]
	[Arguments("Variable", "CS0165", "Use of unassigned local variable 'num'", "num * num", "Door.cs", "the variable has a value")]
	[Arguments("Variable", "CS8329", "Cannot use property 'Pose.Rotation' as a ref or out value because it is a readonly variable", "num * num", "Door.cs", "there is no variable that could be readonly")]
	[Arguments("Variable", "CS0177", "The out parameter 'start' must be assigned to", "num * num", "Door.cs", "it is no out parameter")]
	[Arguments("Structure", "CS0188", "The 'this' object cannot be used before all of its fields have been assigned", "Place(int x)\n", "Place.cs", "the other constructor stores all fields already")]
	[Arguments("Structure", "CS0188", "The 'this' object cannot be used before all of its fields have been assigned", "X++", "Place.cs", "it is no constructor")]
	[Arguments("Structure", "CS0171", "Field 'Door.Normal' must be fully assigned", "Door(int size)", "Door.cs", "a class needs no values")]
	[Arguments("CreateInstance", "CS0304", "Cannot create an instance of the variable type 'T'", "new T\n", "Door.cs", "the object with its values is an argument, and there is no place for the other statements")]
	[Arguments("TypeArgument", "CS1503", "Argument 1: cannot convert from 'Part' to 'Knob'", "Make<Knob>(", "Door.cs", "the call says its type arguments already")]
	[Arguments("AnonymousType", "CS0246", "The type or namespace name 'Part' could not be found", "Part Normal", "Door.cs", "the type has a name")]
	[Arguments("PlayerType", "CS0246", "The type or namespace name 'Part' could not be found", "Part Normal", "Door.cs", "it is not a base type")]
	[Arguments("Cast", "CS0266", "Cannot implicitly convert type 'int' to 'long'", "2;", "Door.cs", "the value is a part of an operation")]
	[Arguments("Cast", "CS0039", "Cannot convert type 'string' to 'System.IComparable'", "size)", "Door.cs", "there is no cast")]
	[Arguments("BaseConstructor", "CS7036", "There is no argument given that corresponds to the required parameter 'size' of 'Door.Door(int)'", "new Part()", "Door.cs", "the error is about another constructor")]
	[Arguments("Constraint", "CS0208", "Cannot declare a pointer to a managed type ('Part')", "Part Normal", "Door.cs", "it is no type parameter")]
	[Arguments("TupleName", "CS8141", "The tuple element names must match", "Part Normal", "Door.cs", "there is no tuple")]
	[Arguments("Modifier", "CS0191", "A readonly field cannot be assigned to", "Normal = new", "Door.cs", "the field can be written")]
	[Arguments("Modifier", "CS0052", "Inconsistent accessibility: field type 'Part' is less accessible than field 'Door.Normal'", "Part Normal", "Door.cs", "the type is in another file")]
	[Arguments("Modifier", "CS8341", "Auto-implemented instance properties in readonly structs must be readonly", "X;", "Place.cs", "the structure is not readonly")]
	[Arguments("Part", "CS0133", "The expression being assigned to 'Door.Limit' must be constant", "3;", "Door.cs", "a constant needs its value")]
	[Arguments("EmptyBody", "CS0246", "The type or namespace name 'Knob' could not be found", "Knob Get", "Door.cs", "the error is not in the code of the method")]
	[Arguments("Member", "CS0246", "The type or namespace name 'Part' could not be found", "class Door", "Door.cs", "a whole type is never removed")]
	public async Task NothingChanges(string repair, string code, string message, string text, string file, string reason)
	{
		using RepairFixture game = RepairFixture.Create(Script);
		string before = game.Read(file);
		await Assert.That(before.ReplaceLineEndings("\n")).Contains(text).Because("the place has to be there");

		RepairChange? change = game.Try(ScriptRepairs.All.Single(r => r.Name == repair), new CompilerMessage("", 0, 0, code, message), text, file);

		using (Assert.Multiple())
		{
			await Assert.That(change).IsNull().Because(reason);
			await Assert.That(game.Read(file)).IsEqualTo(before);
		}
	}
}
