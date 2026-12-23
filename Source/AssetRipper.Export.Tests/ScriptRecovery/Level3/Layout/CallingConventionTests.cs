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
		AddStructure("Doubles", 16, (types.Double, 0), (types.Double, 8));
		AddStructure("FloatDouble", 16, (types.Single, 0), (types.Double, 8));
		AddStructure("Float5", 20, (types.Single, 0), (types.Single, 4), (types.Single, 8), (types.Single, 12), (types.Single, 16));
		AddStructure("Nested", 12, (Find("Float2").ToTypeSignature(), 0), (Find("Float1").ToTypeSignature(), 8));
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
		return platform switch
		{
			NativePlatform.Windows => new WindowsCallingConvention(layout, usesFullySharedCode),
			NativePlatform.SystemV => new SystemVCallingConvention(game.Model, layout, usesFullySharedCode),
			_ => new Arm64CallingConvention(game.Model, layout, usesFullySharedCode),
		};
	}

	private static string Describe(MethodPlacement placement, RegisterFile? registers = null)
	{
		IEnumerable<string> arguments = placement.Arguments.Select(a => string.Join("+", a.Pieces.Select(DescribePiece)) + (a.IsIndirect ? "*" : ""));
		string result = placement.ReturnBuffer is { } buffer
			? $"{DescribeLocation(buffer)}*"
			: string.Join("+", placement.ReturnPieces.Select(DescribePiece));
		return $"{string.Join(" ", [.. arguments, DescribeLocation(placement.MethodInfo)])} -> {result}".TrimEnd();

		string DescribePiece(PlacedPiece piece)
		{
			return $"{DescribeLocation(piece.Location)}:{piece.Size}";
		}

		string DescribeLocation(NativeLocation location)
		{
			return location.IsOnStack ? $"[{location.StackOffset}]" : (registers ?? RegisterFile.X64).GetName(location.Register).ToLowerInvariant();
		}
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

	/// <summary>
	/// Clang gives these signatures the same places.
	/// </summary>
	[Test]
	[Arguments("void ()", "x0:8 x1 ->")]
	[Arguments("static float (float, int, double)", "v0:4 x0:4 v1:8 x1 -> v0:4")]
	[Arguments("static Float3 (Float3, Float2)", "v0:4+v1:4+v2:4 v3:4+v4:4 x0 -> v0:4+v1:4+v2:4")]
	[Arguments("static Mixed (Mixed)", "x0:8+x1:8 x2 -> x0:8+x1:8")]
	[Arguments("static Large (int, Large)", "x0:4 x1:8* x2 -> x8*")]
	[Arguments("static void (int, int, int, int, int, int, int, Tail, int)", "x0:4 x1:4 x2:4 x3:4 x4:4 x5:4 x6:4 [0]:8+[8]:4 [16]:4 [24] ->")]
	[Arguments("static void (Float4, Float3, Float2, float)", "v0:4+v1:4+v2:4+v3:4 v4:4+v5:4+v6:4 [0]:4+[4]:4 [8]:4 x0 ->")]
	[Arguments("static void (Float4, Float4, Float1, double, int)", "v0:4+v1:4+v2:4+v3:4 v4:4+v5:4+v6:4+v7:4 [0]:4 [8]:8 x0:4 x1 ->")]
	[Arguments("static FloatInt (FloatInt, Small3, Empty, Byte1)", "x0:8 x1:3 x2:1 x3:1 x4 -> x0:8")]
	[Arguments("static Nested (Nested, Doubles, FloatDouble)", "v0:4+v1:4+v2:4 v3:8+v4:8 x0:4+x1:8 x2 -> v0:4+v1:4+v2:4")]
	[Arguments("static Tail ()", "x0 -> x0:8+x1:4")]
	[Arguments("static void (int, int, int, int, int, int, int, int, bool, short, float)", "x0:4 x1:4 x2:4 x3:4 x4:4 x5:4 x6:4 x7:4 [0]:1 [8]:2 v0:4 [16] ->")]
	[Arguments("static Float5 (Float5)", "x0:8* x1 -> x8*")]
	public async Task Arm64GivesFloatsRegistersOfTheirOwn(string method, string expected)
	{
		MethodPlacement placement = CreateConvention(NativePlatform.Arm64).GetPlacement(CreateMethod(method));

		using (Assert.Multiple())
		{
			await Assert.That(Describe(placement, RegisterFile.Arm64)).IsEqualTo(expected);
			await Assert.That(placement.AreNarrowArgumentsExtended).IsFalse();
			await Assert.That(placement.ReturnsBufferAddress).IsFalse();
		}
	}

	[Test]
	[Arguments("static void (Sized)")]
	[Arguments("static SameSize ()")]
	public async Task Arm64DoesNotPlaceFloatsWithAnUnusualDeclaration(string method)
	{
		StubException? exception = await Assert.That(() => CreateConvention(NativePlatform.Arm64).GetPlacement(CreateMethod(method))).Throws<StubException>();

		await Assert.That(exception!.Reason).IsEqualTo(StubReason.UnknownTypeLayout);
	}

	[Test]
	public async Task Arm64CalleesKeepOnlyHalfOfSomeVectors()
	{
		ICallingConvention convention = CreateConvention(NativePlatform.Arm64);
		string preserved = string.Join(' ', convention.Registers.All.Where(convention.IsPreserved).Select(convention.Registers.GetName));
		string halves = string.Join(' ', convention.Registers.All.Where(convention.IsLowerHalfPreserved).Select(convention.Registers.GetName));

		using (Assert.Multiple())
		{
			await Assert.That(preserved).IsEqualTo("X19 X20 X21 X22 X23 X24 X25 X26 X27 X28 X29 SP");
			await Assert.That(halves).IsEqualTo("V8 V9 V10 V11 V12 V13 V14 V15");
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
