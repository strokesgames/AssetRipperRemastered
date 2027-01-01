using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AssetRipper.Processing.Assemblies;

namespace AssetRipper.Export.Tests.Scripts.LibraryFixes;

internal class ObjectAttributeValueTests
{
	private const string Library = """
		public class ControlAttribute : System.Attribute
		{
			public ControlAttribute() { }
			public ControlAttribute(object value) { }
			public object Min { get; set; }
			public object Max;
			public string Name { get; set; }
		}
		public class Stick
		{
			[Control(Max = 2, Min = -1f, Name = "x")]
			public int X;
			[Control(typeof(string))]
			public int Y;
		}
		""";

	[Test]
	public async Task ValuesOfMembersThatAreObjectsCanBeRead()
	{
		using LibraryGame game = new();
		AssemblyDefinition library = await game.AddLibrary("Controls", Library);
		// This is what Cpp2IL writes: the member has the type of its value.
		foreach (CustomAttributeNamedArgument argument in GetAttribute(library, "X").Signature!.NamedArguments)
		{
			if (argument.Argument.Element is BoxedArgument boxed)
			{
				argument.ArgumentType = boxed.Type;
			}
		}

		string before = Read(game, library, "X");
		game.Process(new ObjectAttributeValueProcessor());

		using (Assert.Multiple())
		{
			await Assert.That(before).IsNotEqualTo("Max=2 Min=-1 Name=x").Because("otherwise this test shows nothing");
			await Assert.That(Read(game, library, "X")).IsEqualTo("Max=2 Min=-1 Name=x");
		}
	}

	[Test]
	public async Task ATypeThatIsPassedAsAnObjectCanBeRead()
	{
		using LibraryGame game = new();
		AssemblyDefinition library = await game.AddLibrary("Controls", Library);
		CustomAttributeSignature signature = GetAttribute(library, "Y").Signature!;
		string expected = Read(game, library, "Y");
		// Cpp2IL writes the name of the type without saying that it is one.
		BoxedArgument type = (BoxedArgument)signature.FixedArguments[0].Element!;
		signature.FixedArguments[0] = new CustomAttributeArgument(type.Type, type.Value);

		string before = Read(game, library, "Y");
		game.Process(new ObjectAttributeValueProcessor());

		using (Assert.Multiple())
		{
			await Assert.That(expected).Contains("System.String");
			await Assert.That(before).IsNotEqualTo(expected).Because("otherwise this test shows nothing");
			await Assert.That(Read(game, library, "Y")).IsEqualTo(expected);
		}
	}

	private static CustomAttribute GetAttribute(AssemblyDefinition library, string field)
	{
		return library.ManifestModule!.TopLevelTypes.Single(type => type.Name == "Stick").Fields.Single(candidate => candidate.Name == field).CustomAttributes.Single();
	}

	/// <summary>
	/// Saves the library and reads the attribute of a field.
	/// </summary>
	private static string Read(LibraryGame game, AssemblyDefinition library, string field)
	{
		try
		{
			CustomAttributeSignature signature = GetAttribute(AssemblyDefinition.FromBytes(game.Save(library), createRuntimeContext: false), field).Signature!;
			IEnumerable<string?> fixedArguments = signature.FixedArguments.Select(argument => GetText(argument.Element));
			IEnumerable<string?> namedArguments = signature.NamedArguments.Select(argument => $"{argument.MemberName}={GetText(argument.Argument.Element)}");
			return string.Join(' ', fixedArguments.Concat(namedArguments));
		}
		catch (Exception exception) when (exception is not OutOfMemoryException)
		{
			return exception.GetType().Name;
		}
	}

	private static string? GetText(object? element)
	{
		return element is BoxedArgument boxed ? $"{boxed.Value}" : $"{element}";
	}
}
