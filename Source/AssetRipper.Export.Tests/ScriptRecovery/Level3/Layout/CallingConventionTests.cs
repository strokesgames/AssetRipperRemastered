using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Runtime;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using Iced.Intel;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Layout;

/// <summary>
/// The expected placements are written as text: one word for each argument with its pieces, then the <c>MethodInfo*</c>, then the result.
/// A piece is a register or a place on the stack with its number of bytes, <c>*</c> stands for an address, and <c>-></c> comes before the
/// result.
/// </summary>
internal class CallingConventionTests
{
	private readonly SampleGame game = new();
	private readonly HandmadeFieldTables tables = new();
	private readonly TypeDefinition owner;

	public CallingConventionTests()
	{
		CorLibTypeFactory types = game.Scripts.CorLibTypeFactory;
		owner = game.Scripts.AddType(null, "Signatures");
		AddStructure("Byte1", 1, (types.Byte, 0));
		AddStructure("Float1", 4, (types.Single, 0));
		AddStructure("Float2", 8, (types.Single, 0), (types.Single, 4));
		AddStructure("Float3", 12, (types.Single, 0), (types.Single, 4), (types.Single, 8));
		AddStructure("Float4", 16, (types.Single, 0), (types.Single, 4), (types.Single, 8), (types.Single, 12));
		AddStructure("Double1", 8, (types.Double, 0));
		AddStructure("Mixed", 16, (types.Int64, 0), (types.Double, 8));
		AddStructure("FloatInt", 8, (types.Single, 0), (types.Int32, 4));
		AddStructure("Tail", 16, (types.Int64, 0), (types.Int32, 8));
		AddStructure("Small3", 3, (types.Byte, 0), (types.Byte, 1), (types.Byte, 2));
		AddStructure("Large", 24, (types.Int64, 0), (types.Int64, 8), (types.Int64, 16));
		AddStructure("Empty", 1);
		game.Scripts.AddStructure("Sized", types.Single).ClassLayout = new ClassLayout(0, 8);
		tables.Set(Find("Sized"), 0).SetSize(Find("Sized"), 8);
		// The size is the one that the structure would have anyway, but it changes the C++ code and with it the registers.
		game.Scripts.AddStructure("SameSize", types.Single).ClassLayout = new ClassLayout(0, 4);
		tables.Set(Find("SameSize"), 0).SetSize(Find("SameSize"), 4);
		tables.SetSize(game.FindType("Overlay").Definition!, 4);
	}

	private void AddStructure(string name, int size, params (TypeSignature Type, int Offset)[] fields)
	{
		TypeDefinition type = game.Scripts.AddStructure(name, [.. fields.Select(f => f.Type)]);
		tables.Set(type, [.. fields.Select(f => f.Offset)]).SetSize(type, size);
	}

	private TypeDefinition Find(string name)
	{
		return game.Scripts.TopLevelTypes.Single(t => t.Name == name);
	}

	private TypeSignature GetSignature(string name)
	{
		CorLibTypeFactory types = game.Scripts.CorLibTypeFactory;
		return name switch
		{
			"void" => types.Void,
			"bool" => types.Boolean,
			"short" => types.Int16,
			"int" => types.Int32,
			"long" => types.Int64,
			"float" => types.Single,
			"double" => types.Double,
			"string" => types.String,
			"ref int" => types.Int32.MakeByReferenceType(),
			_ => Find(name).ToTypeSignature(),
		};
	}

	/// <summary>
	/// Creates a method from a text such as <c>static int (float, Point)</c>.
	/// </summary>
	private ManagedMethod CreateMethod(string text)
	{
		bool isStatic = text.StartsWith("static ", StringComparison.Ordinal);
		string[] parts = (isStatic ? text[7..] : text).Split('(', ')');
		string[] parameters = parts[1].Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
		MethodDefinition method = owner.AddMethod($"M{owner.Methods.Count}", isStatic ? MethodAttributes.Static : 0, GetSignature(parts[0].Trim()), [.. parameters.Select(GetSignature)]);
		return game.Model.GetManagedMethod(method);
	}

	private ICallingConvention CreateConvention(NativePlatform platform, Func<ManagedMethod, bool>? usesFullySharedCode = null)
	{
		TypeLayout layout = new(game.Model, tables, false);
		usesFullySharedCode ??= _ => false;
		return platform is NativePlatform.Windows
			? new WindowsCallingConvention(layout, usesFullySharedCode)
			: new SystemVCallingConvention(game.Model, layout, usesFullySharedCode);
	}

	private static string Describe(MethodPlacement placement)
	{
		IEnumerable<string> arguments = placement.Arguments.Select(a => string.Join("+", a.Pieces.Select(DescribePiece)) + (a.IsIndirect ? "*" : ""));
		string result = placement.ReturnBuffer is { } buffer
			? $"{DescribeLocation(buffer)}*"
			: string.Join("+", placement.ReturnPieces.Select(DescribePiece));
		return $"{string.Join(" ", [.. arguments, DescribeLocation(placement.MethodInfo)])} -> {result}".TrimEnd();
	}

	private static string DescribePiece(PlacedPiece piece)
	{
		return $"{DescribeLocation(piece.Location)}:{piece.Size}";
	}

	private static string DescribeLocation(NativeLocation location)
	{
		return location.IsOnStack ? $"[{location.StackOffset}]" : RegisterFile.X64.GetName(location.Register).ToLowerInvariant();
	}

	[Test]
	[Arguments("void ()", "rcx:8 rdx ->")]
	[Arguments("static int (int, long, bool)", "rcx:4 rdx:8 r8:1 r9 -> rax:4")]
	[Arguments("static float (float, int, double)", "xmm0:4 rdx:4 xmm2:8 r9 -> xmm0:4")]
	[Arguments("string (int, float, ref int, short)", "rcx:8 rdx:4 xmm2:4 r9:8 [40]:2 [48] -> rax:8")]
	[Arguments("static void (Byte1, Float1, Float2, Double1)", "rcx:1 rdx:4 r8:8 r9:8 [40] ->")]
	[Arguments("static void (Float3, Small3, Large)", "rcx:8* rdx:8* r8:8* r9 ->")]
	[Arguments("static Float2 ()", "rcx -> rax:8")]
	[Arguments("static Float3 (int)", "rdx:4 r8 -> rcx*")]
	[Arguments("Small3 (float)", "rdx:8 xmm2:4 r9 -> rcx*")]
	[Arguments("static Empty (Sized, Overlay)", "rcx:8 rdx:4 r8 -> rax:1")]
	public async Task WindowsGivesEveryArgumentOnePosition(string method, string expected)
	{
		MethodPlacement placement = CreateConvention(NativePlatform.Windows).GetPlacement(CreateMethod(method));

		using (Assert.Multiple())
		{
			await Assert.That(Describe(placement)).IsEqualTo(expected);
			await Assert.That(placement.AreNarrowArgumentsExtended).IsFalse();
		}
	}

	[Test]
	[Arguments("void ()", "rdi:8 rsi ->")]
	[Arguments("static int (int, long, bool)", "rdi:4 rsi:8 rdx:1 rcx -> rax:4")]
	[Arguments("static float (float, int, double)", "xmm0:4 rdi:4 xmm1:8 rsi -> xmm0:4")]
	[Arguments("static void (int, int, int, int, int, int, bool, float)", "rdi:4 rsi:4 rdx:4 rcx:4 r8:4 r9:4 [8]:1 xmm0:4 [16] ->")]
	[Arguments("static void (Byte1, Float1, Float2, Double1)", "rdi:1 xmm0:4 xmm1:8 xmm2:8 rsi ->")]
	[Arguments("static void (Float3, Small3, Large, int)", "xmm0:8+xmm1:4 rdi:3 [8]:8+[16]:8+[24]:8 rsi:4 rdx ->")]
	[Arguments("static Float4 (Mixed, FloatInt, Tail)", "rdi:8+xmm0:8 rsi:8 rdx:8+rcx:4 r8 -> xmm0:8+xmm1:8")]
	[Arguments("static Tail (int, int, int, int, int, Tail, int)", "rdi:4 rsi:4 rdx:4 rcx:4 r8:4 [8]:8+[16]:8 r9:4 [24] -> rax:8+rdx:4")]
	[Arguments("static Mixed ()", "rdi -> rax:8+xmm0:8")]
	[Arguments("static Large (int)", "rsi:4 rdx -> rdi*")]
	[Arguments("static Empty (Empty)", "rdi:1 rsi -> rax:1")]
	public async Task SystemVSplitsStructuresIntoWords(string method, string expected)
	{
		MethodPlacement placement = CreateConvention(NativePlatform.SystemV).GetPlacement(CreateMethod(method));

		using (Assert.Multiple())
		{
			await Assert.That(Describe(placement)).IsEqualTo(expected);
			await Assert.That(placement.AreNarrowArgumentsExtended).IsTrue();
		}
	}

	[Test]
	[Arguments("static void (Sized)")]
	[Arguments("static Sized ()")]
	[Arguments("static void (SameSize)")]
	[Arguments("static void (Overlay)")]
	public async Task SystemVDoesNotPlaceAStructureWithAnUnusualDeclaration(string method)
	{
		StubException? exception = await Assert.That(() => CreateConvention(NativePlatform.SystemV).GetPlacement(CreateMethod(method))).Throws<StubException>();

		await Assert.That(exception!.Reason).IsEqualTo(StubReason.UnknownTypeLayout);
	}

	[Test]
	[Arguments(NativePlatform.Windows)]
	[Arguments(NativePlatform.SystemV)]
	public async Task MethodsWithoutStructuresAreAsInTheSamples(NativePlatform platform)
	{
		SampleCallingConvention samples = new(platform);
		ICallingConvention convention = CreateConvention(platform);

		using (Assert.Multiple())
		{
			await Assert.That(convention.ShadowSpace).IsEqualTo(samples.ShadowSpace);
			foreach (SampleMethod sample in SampleMethods.GetAll(game))
			{
				await Assert.That(Describe(convention.GetPlacement(sample.Method))).IsEqualTo(Describe(samples.GetPlacement(sample.Method))).Because(sample.ToString());
			}
			foreach (Register register in Enumerable.Range(0, 16).SelectMany(i => (Register[])[Register.RAX + i, Register.XMM0 + i]))
			{
				await Assert.That(convention.IsPreserved(register)).IsEqualTo(samples.IsPreserved(register)).Because(register.ToString());
			}
		}
	}

	[Test]
	[Arguments(NativePlatform.Windows)]
	[Arguments(NativePlatform.SystemV)]
	public async Task GenericCodeHasNoPlacement(NativePlatform platform)
	{
		ManagedMethod open = game.FindMethod("Box`1", "Get");
		ManagedType box = game.Model.GetManagedType(open.Definition.DeclaringType!.MakeGenericInstanceType(false, [game.Int32.Signature]));
		ManagedMethod closed = game.Model.GetManagedMethod(box, open.Definition, []);

		using (Assert.Multiple())
		{
			await Assert.That(Describe(CreateConvention(platform).GetPlacement(closed))).EndsWith("-> rax:4");
			await Assert.That(GetReason(CreateConvention(platform), open)).IsEqualTo(StubReason.GenericCode);
			await Assert.That(GetReason(CreateConvention(platform, m => m == closed), closed)).IsEqualTo(StubReason.GenericCode).Because("the code is made for all types");
		}

		static StubReason? GetReason(ICallingConvention convention, ManagedMethod method)
		{
			try
			{
				convention.GetPlacement(method);
				return null;
			}
			catch (StubException exception)
			{
				return exception.Reason;
			}
		}
	}
}
