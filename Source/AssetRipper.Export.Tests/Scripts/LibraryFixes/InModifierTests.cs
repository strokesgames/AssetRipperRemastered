using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AssetRipper.Processing.Assemblies;

namespace AssetRipper.Export.Tests.Scripts.LibraryFixes;

internal class InModifierTests
{
	private const string Library = """
		namespace Shapes
		{
			public interface IShape { void Move(in int distance, int count); }
			public delegate void Moved(in int distance, ref int count);
			public abstract class Shape
			{
				protected int size;
				public ref readonly int Size => ref size;
				public ref readonly int GetSize() { return ref size; }
				public ref int Change() { return ref size; }
				public abstract void Grow(in int amount, out int old);
				public virtual int this[in int index] { get { return index; } set { size = value; } }
				public void Paint(in int color) { size = color; }
			}
			public interface IBox<T> { ref readonly T Value { get; } void Put(in T value); }
			public class Box<T> : IBox<T>
			{
				private T item;
				public ref readonly T Value => ref item;
				public void Put(in T value) { item = value; }
				public void Refill(Box<T> other) { other.Fill(item); }
				public virtual void Fill(in T value) { item = value; }
			}
		}
		""";

	private const string Scripts = """
		namespace Shapes
		{
			public class Square : Shape, IShape
			{
				public override void Grow(in int amount, out int old) { old = amount; }
				public override int this[in int index] { get { return size; } set { } }
				public void Move(in int distance, int count) { size = distance; }
			}
			public class Circle : IShape
			{
				void IShape.Move(in int distance, int count) { }
			}
			public static class User
			{
				public static int Run(Shape shape, IShape other, Moved moved, IBox<int> box, Box<string> texts)
				{
					int count = 0;
					moved(1, ref count);
					shape.Grow(2, out count);
					shape.Paint(3);
					other.Move(4, count);
					box.Put(5);
					texts.Fill("6");
					return shape.Size + shape.GetSize() + shape.Change() + shape[in count] + box.Value;
				}
			}
		}
		""";

	[Test]
	public async Task ScriptsCanUseALibraryWithReadOnlyReferences()
	{
		using LibraryGame game = new();
		AssemblyDefinition library = await game.AddLibrary("Shapes", Library);
		RemoveModifiers(library);
		game.Save(library);

		List<string> before = await game.CompileScripts(Scripts);
		game.Process(new InModifierProcessor());
		List<string> after = await game.CompileScripts(Scripts);

		using (Assert.Multiple())
		{
			await Assert.That(before.Any(error => error.Contains("CS0570", StringComparison.Ordinal))).IsTrue().Because("otherwise this test shows nothing");
			await Assert.That(after).IsEmpty();
		}
	}

	/// <summary>
	/// The metadata of an IL2CPP game has no place for the attribute of a result, only for the one of the property.
	/// </summary>
	[Test]
	public async Task TheAttributeOfThePropertyIsEnough()
	{
		const string scripts = """
			namespace Shapes
			{
				public class Door : IBox<int>
				{
					private int item;
					public ref readonly int Value => ref item;
					public void Put(in int value) { item = value; }
				}
				public static class User { public static int Run(Shape shape, IBox<int> box) { return shape.Size + box.Value; } }
			}
			""";
		using LibraryGame game = new();
		AssemblyDefinition library = await game.AddLibrary("Shapes", Library);
		RemoveModifiers(library);
		foreach (MethodDefinition getter in library.ManifestModule!.GetAllTypes().SelectMany(type => type.Methods).Where(method => method.IsGetMethod))
		{
			foreach (ParameterDefinition result in getter.ParameterDefinitions.Where(parameter => parameter.Sequence == 0).ToList())
			{
				getter.ParameterDefinitions.Remove(result);
			}
		}
		game.Save(library);

		List<string> before = await game.CompileScripts(scripts);
		game.Process(new InModifierProcessor());
		List<string> after = await game.CompileScripts(scripts);

		using (Assert.Multiple())
		{
			await Assert.That(before).IsNotEmpty();
			await Assert.That(after).IsEmpty();
		}
	}

	[Test]
	public async Task SignaturesAreThoseOfTheCompiler()
	{
		using LibraryGame game = new();
		AssemblyDefinition library = await game.AddLibrary("Shapes", Library);
		AssemblyDefinition user = await game.AddLibrary("User", Scripts);
		List<string> original = [.. GetSignatures(library), .. GetSignatures(user)];

		RemoveModifiers(library);
		RemoveModifiers(user);
		List<string> without = [.. GetSignatures(library), .. GetSignatures(user)];
		game.Process(new InModifierProcessor());

		using (Assert.Multiple())
		{
			await Assert.That(without.Count(signature => signature.Contains("InAttribute", StringComparison.Ordinal))).IsEqualTo(0);
			await Assert.That(original.Count(signature => signature.Contains("InAttribute", StringComparison.Ordinal))).IsGreaterThan(20);
			await Assert.That(new List<string>([.. GetSignatures(library), .. GetSignatures(user)])).IsEquivalentTo(original);
		}
	}

	/// <summary>
	/// The methods and properties of a library and what its code refers to.
	/// </summary>
	private static IEnumerable<string> GetSignatures(AssemblyDefinition assembly)
	{
		ModuleDefinition module = assembly.ManifestModule!;
		foreach (TypeDefinition type in module.GetAllTypes())
		{
			foreach (MethodDefinition method in type.Methods)
			{
				yield return $"{type.FullName}.{method.Name}: {method.Signature}";
			}
			foreach (PropertyDefinition property in type.Properties)
			{
				yield return $"{type.FullName}.{property.Name}: {property.Signature}";
			}
		}
		foreach (MemberReference reference in module.GetImportedMemberReferences().Where(reference => reference.IsMethod))
		{
			yield return $"{module.Name} uses {reference.DeclaringType}.{reference.Name}: {reference.Signature}";
		}
	}

	/// <summary>
	/// The metadata of an IL2CPP game has no modifiers.
	/// </summary>
	private static void RemoveModifiers(AssemblyDefinition assembly)
	{
		ModuleDefinition module = assembly.ManifestModule!;
		List<MethodSignatureBase?> signatures =
		[
			.. module.GetAllTypes().SelectMany(type => type.Methods).Select(method => method.Signature),
			.. module.GetAllTypes().SelectMany(type => type.Properties).Select(property => property.Signature),
			.. module.GetImportedMemberReferences().Select(reference => reference.Signature as MethodSignature),
		];
		foreach (MethodSignatureBase signature in signatures.OfType<MethodSignatureBase>())
		{
			signature.ReturnType = RemoveModifier(signature.ReturnType);
			for (int i = 0; i < signature.ParameterTypes.Count; i++)
			{
				signature.ParameterTypes[i] = RemoveModifier(signature.ParameterTypes[i]);
			}
		}
	}

	private static TypeSignature RemoveModifier(TypeSignature type)
	{
		return type is CustomModifierTypeSignature modified ? modified.BaseType : type;
	}
}
