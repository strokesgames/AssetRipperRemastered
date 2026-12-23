using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.Primitives;
using Cpp2IL.Core.Api;
using Cpp2IL.Core.Model.Contexts;
using Iced.Intel;
using System.Collections.Immutable;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Cpp2IlApi = Cpp2IL.Core.Cpp2IlApi;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Runtime;

/// <summary>
/// Compares what is found out about a real build with what the compiler and the linker wrote about it.
/// </summary>
/// <remarks>
/// <para>
/// <c>ASSETRIPPER_RUNTIME_BINARY</c>, <c>ASSETRIPPER_RUNTIME_METADATA</c> and <c>ASSETRIPPER_RUNTIME_VERSION</c> name the build: the
/// <c>GameAssembly.dll</c> or <c>libil2cpp.so</c>, the <c>global-metadata.dat</c> and the version of Unity. The other files are optional,
/// and a test without its file is skipped. All of them are text with tabs between the columns.
/// </para>
/// <list type="bullet">
/// <item><c>ASSETRIPPER_RUNTIME_SYMBOLS</c>: the address in hexadecimal and the name of each function, from the PDB or the symbol table.</item>
/// <item>
/// <c>ASSETRIPPER_RUNTIME_SIGNATURES</c>: the symbol of a method, its result and its parameters as the compiler passes them, for example from
/// the generated C++ compiled to LLVM code. A parameter is <c>i32</c>, <c>f32</c>, <c>f64</c>, <c>v64</c> for two numbers in one vector
/// register, <c>p</c> for a pointer, <c>mem</c> for a copy on the stack or <c>sret</c> for the address of the result.
/// </item>
/// <item><c>ASSETRIPPER_RUNTIME_OFFSETS</c>: a structure of the generated C++, a field or <c>-</c>, and the offset of the field or the size.</item>
/// </list>
/// </remarks>
internal partial class RuntimeValidation
{
	private const string Requirements = "Needs an IL2CPP build. The remarks of the class say which environment variables name it.";

	/// <summary>
	/// What the name of a function with a role has to contain, in the names of either compiler.
	/// </summary>
	private static readonly Dictionary<HelperRole, string[]> SymbolNames = new()
	{
		[HelperRole.InitializeMetadata] = ["il2cpp_codegen_initialize_runtime_metadata"],
		[HelperRole.InitializeClass] = ["il2cpp_codegen_runtime_class_init", "il2cpp_runtime_class_init"],
		[HelperRole.AllocateObject] = ["il2cpp_codegen_object_new", "il2cpp_object_new"],
		[HelperRole.AllocateArray] = ["SZArrayNew"],
		[HelperRole.Box] = ["_Z3BoxP11Il2CppClassPv", "il2cpp_value_box"],
		[HelperRole.ResolveInternalCall] = ["il2cpp_codegen_resolve_icall"],
		[HelperRole.WriteBarrier] = ["_Z25Il2CppCodeGenWriteBarrierPPvS_", "Il2CppCodeGenWriteBarrier"],
		[HelperRole.CheckNull] = ["_Z9NullCheckPv", "NullCheck"],
		[HelperRole.MemoryBarrier] = ["il2cpp_codegen_memory_barrier", "FullMemoryBarrier", "Thread13MemoryBarrier", "Thread::MemoryBarrier"],
		[HelperRole.Throw] = ["il2cpp_codegen_raise_exception"],
		[HelperRole.Rethrow] = ["il2cpp_codegen_rethrow_exception"],
		[HelperRole.ThrowNullReference] = ["il2cpp_codegen_raise_null_reference_exception"],
		[HelperRole.ThrowIndexOutOfRange] = ["il2cpp_codegen_raise_index_out_of_range_exception"],
		[HelperRole.ThrowDivideByZero] = ["il2cpp_codegen_raise_divide_by_zero_exception"],
		[HelperRole.ThrowOverflow] = ["il2cpp_codegen_raise_overflow_exception"],
		[HelperRole.ThrowInvalidCast] = ["RaiseInvalidCastException"],
		[HelperRole.ThrowArrayTypeMismatch] = ["il2cpp_codegen_raise_array_type_mismatch_exception"],
		[HelperRole.IsAssignableFrom] = ["il2cpp_codegen_class_is_assignable_from"],
		[HelperRole.PrepareClass] = ["InitFromCodegenSlow"],
		[HelperRole.GetClass] = ["il2cpp_codegen_class_from_type"],
		[HelperRole.PrepareMethod] = ["InitRgctxFromCodegenSlow"],
		[HelperRole.CreateArrayTypeMismatch] = ["il2cpp_codegen_get_array_type_mismatch_exception"],
		[HelperRole.Unbox] = ["Unbox_internal", "UnBox"],
		[HelperRole.IsInstance] = ["_Z6IsInstP12Il2CppObjectP11Il2CppClass", "IsInst"],
		[HelperRole.CastClass] = ["Castclass"],
		[HelperRole.ProbeStack] = ["__chkstk"],
	};

	/// <summary>
	/// What the names of the functions that a piece of code calls have to contain if it throws an exception. The compiler moves such pieces
	/// out of their methods, and then they have no name of their own.
	/// </summary>
	private static readonly Dictionary<HelperRole, string[]> CalledNames = new()
	{
		[HelperRole.Throw] = ["raise_exception"],
		[HelperRole.ThrowNullReference] = ["null_reference_exception"],
		[HelperRole.ThrowIndexOutOfRange] = ["index_out_of_range_exception"],
		[HelperRole.ThrowDivideByZero] = ["divide_by_zero_exception"],
		[HelperRole.ThrowOverflow] = ["overflow_exception"],
		[HelperRole.ThrowInvalidCast] = ["InvalidCastException", "invalid_cast_exception"],
		[HelperRole.ThrowArrayTypeMismatch] = ["array_type_mismatch_exception"],
	};

	/// <summary>
	/// Only code from before Unity 2021 reads this, so nothing shows where it is.
	/// </summary>
	private static readonly RuntimeOffset[] UnprovenOffsets = [RuntimeOffset.ClassHasConstructor];

	private static readonly Lazy<GameRuntime> SharedRuntime = new(LoadRuntime);

	[Test]
	[Explicit]
	[NotInParallel(nameof(Cpp2IlApi))]
	public async Task EveryRoleMatchesTheSymbols()
	{
		Dictionary<ulong, List<string>> symbols = ReadSymbols();
		GameRuntime runtime = GetRuntime();
		StringBuilder report = new();
		List<string> mismatches = [];
		CodeRunReader code = new(runtime.Image);
		foreach (HelperRole role in Enum.GetValues<HelperRole>())
		{
			IReadOnlyList<RuntimeHelper> helpers = runtime.Helpers.GetAll(role);
			foreach (RuntimeHelper helper in helpers.Where(h => symbols.ContainsKey(h.Address)))
			{
				string names = string.Join(" ", symbols[helper.Address].Take(3));
				bool isRight = SymbolNames.TryGetValue(role, out string[]? expected) && symbols[helper.Address].Any(name => expected.Any(e => name.Contains(e, StringComparison.Ordinal)));
				report.AppendLine($"{(isRight ? "right" : "WRONG")} {role} {helper.Address:x}{(helper.NeverReturns ? " never returns" : "")}: {names}");
				if (!isRight)
				{
					mismatches.Add($"{role} {helper.Address:x} {names}");
				}
			}
			RuntimeHelper[] unnamed = [.. helpers.Where(h => !symbols.ContainsKey(h.Address))];
			if (unnamed.Length == 0)
			{
				continue;
			}
			// These are parts of methods that the compiler moved away, and stubs for imported functions, whose names decide about the role.
			RuntimeHelper[] parts = [.. unnamed.Where(h => code.Read(h.Address).End is not CodeRunEnd.JumpThroughPointer)];
			foreach (RuntimeHelper part in parts)
			{
				string[] called = [.. FindCalledFunctions(code, part.Address).SelectMany(a => symbols.GetValueOrDefault(a, []))];
				if (!CalledNames.TryGetValue(role, out string[]? expected) || !called.Any(name => expected.Any(e => name.Contains(e, StringComparison.Ordinal))))
				{
					mismatches.Add($"{role} {part.Address:x} calls {string.Join(" ", called.Take(3))}");
				}
			}
			report.AppendLine($"      {role}: {parts.Length} parts of methods and {unnamed.Length - parts.Length} imported functions, for example {unnamed[0].Address:x}");
		}
		Write(report);

		await Assert.That(mismatches.Take(20)).IsEmpty();
		await Assert.That(runtime.Helpers.GetAll(HelperRole.InitializeMetadata)).IsNotEmpty();
	}

	[Test]
	[Explicit]
	[NotInParallel(nameof(Cpp2IlApi))]
	public async Task EveryOffsetIsProven()
	{
		GameRuntime runtime = GetRuntime();
		StringBuilder report = new();
		using (Assert.Multiple())
		{
			foreach (RuntimeOffset offset in Enum.GetValues<RuntimeOffset>())
			{
				RuntimeOffsetStatus status = runtime.Layout.GetStatus(offset);
				report.AppendLine($"{offset}: {status} {string.Join(" ", runtime.FoundOffsets.Where(f => f.Offset == offset).Select(f => f.Value))}");
				await Assert.That(status).IsEqualTo(UnprovenOffsets.Contains(offset) ? RuntimeOffsetStatus.Unproven : RuntimeOffsetStatus.Proven).Because(offset.ToString());
			}
		}
		Write(report);
	}

	[Test]
	[Explicit]
	[NotInParallel(nameof(Cpp2IlApi))]
	public async Task AddressesAndOwnersAreInverseAndMatchTheSymbols()
	{
		Dictionary<ulong, List<string>> symbols = ReadSymbols();
		GameRuntime runtime = GetRuntime();
		StringBuilder report = new();
		List<string> mistakes = [];
		int owners = 0;
		int shared = 0;
		int unresolved = 0;
		ImmutableArray<ulong> addresses = ((GameMethods)runtime.Methods).Addresses;
		foreach (ulong address in addresses)
		{
			ImmutableArray<ManagedMethod> methods;
			try
			{
				methods = runtime.Methods.GetOwners(address);
			}
			catch (StubException exception)
			{
				unresolved++;
				report.AppendLine($"{address:x} has an owner that does not resolve: {exception.Message}");
				continue;
			}
			owners += methods.Length;
			shared += methods.Length > 1 ? 1 : 0;
			mistakes.AddRange(methods.Where(m => runtime.Methods.GetAddress(m) != address).Select(m => $"{m} is not at {address:x}"));
			HashSet<string> expected = [.. symbols.GetValueOrDefault(address, []).Select(GetMethodName).OfType<string>()];
			HashSet<string> actual = [.. methods.Select(GetSymbolName)];
			if (!expected.SetEquals(actual))
			{
				mistakes.Add($"{address:x} has {string.Join(" ", actual.Take(3))} instead of {string.Join(" ", expected.Take(3))}");
			}
		}
		report.Insert(0, $"{addresses.Length} addresses, {owners} owners, {shared} addresses with several, {unresolved} not resolved{Environment.NewLine}");
		Write(report);

		await Assert.That(mistakes.Take(20)).IsEmpty();
	}

	[Test]
	[Explicit]
	[NotInParallel(nameof(Cpp2IlApi))]
	public async Task EveryMetadataSlotMatchesItsSymbol()
	{
		Dictionary<ulong, List<string>> symbols = ReadSymbols();
		GameRuntime runtime = GetRuntime();
		TermFactory terms = new(EngineLimits.Default);
		List<string> mistakes = [];
		Dictionary<string, int> unresolved = new(StringComparer.Ordinal);
		Dictionary<string, int> matching = new(StringComparer.Ordinal);
		foreach ((ulong address, List<string> names) in symbols)
		{
			// Two variables with the same content can have one address, and then the names differ in their hashes only.
			Match match = SlotSymbol().Match(names[0]);
			if (!match.Success)
			{
				continue;
			}
			string kind = match.Groups["kind"].Value;
			string expected = match.Groups["name"].Value;
			try
			{
				if (runtime.MetadataSlots.Find(address) is not { } slot)
				{
					mistakes.Add($"{address:x} is no slot instead of {names[0]}");
					continue;
				}
				Term term = slot.ToTerm(terms);
				(string actualKind, string actual) = (term.Kind, term.Tag) switch
				{
					(TermKind.TypeHandle, ManagedType type) => ("_il2cpp_TypeInfo_var", GetSymbolName(type.Signature)),
					(TermKind.TypeToken, ManagedType type) => ("_0_0_0_var", GetSymbolName(type.Signature)),
					(TermKind.MethodHandle, ManagedMethod method) => ("_RuntimeMethod_var", GetSymbolName(method)),
					(TermKind.FieldHandle, ManagedField field) => ("_FieldInfo_var", GetSymbolName(field.Owner.Signature)),
					(_, string text) => ("", Convert.ToHexString(SHA1.HashData(Encoding.Unicode.GetBytes(text)))),
					_ => ("", term.ToString()),
				};
				if (kind != actualKind || expected != actual)
				{
					mistakes.Add($"{address:x} is {actual}{actualKind} instead of {names[0]}");
				}
				matching[actualKind] = matching.GetValueOrDefault(actualKind) + 1;
			}
			catch (StubException exception)
			{
				unresolved[exception.Reason.ToString()] = unresolved.GetValueOrDefault(exception.Reason.ToString()) + 1;
			}
		}
		StringBuilder report = new();
		report.AppendLine($"{string.Join(", ", matching.Select(p => $"{p.Value} {(p.Key.Length > 0 ? p.Key : "text")}"))}, {mistakes.Count} wrong");
		report.AppendLine($"not resolved: {string.Join(", ", unresolved.Select(p => $"{p.Value} {p.Key}"))}");
		Write(report);

		await Assert.That(mistakes.Take(20)).IsEmpty();
		await Assert.That(matching.Count).IsEqualTo(5);
	}

	[Test]
	[Explicit]
	[NotInParallel(nameof(Cpp2IlApi))]
	public async Task EveryPlacementMatchesTheCompiler()
	{
		string[] lines = ReadLines("ASSETRIPPER_RUNTIME_SIGNATURES");
		Dictionary<string, ulong> addresses = [];
		foreach ((ulong address, List<string> names) in ReadSymbols())
		{
			names.ForEach(n => addresses.TryAdd(n, address));
		}
		GameRuntime runtime = GetRuntime();
		StringBuilder report = new();
		List<string> mistakes = [];
		Dictionary<string, int> unplaced = new(StringComparer.Ordinal);
		int matching = 0;
		int withStructures = 0;
		foreach (string line in lines)
		{
			string[] columns = line.Split('\t');
			if (GetMethodName(columns[0]) is not { } name || !addresses.TryGetValue(columns[0], out ulong address)
				|| runtime.Methods.GetOwners(address).Where(m => !m.IsGeneric && GetSymbolName(m) == name).ToArray() is not [ManagedMethod method])
			{
				continue;
			}
			try
			{
				MethodPlacement placement = runtime.CallingConvention.GetPlacement(method);
				string[] parameters = columns[2].Split(' ', StringSplitOptions.RemoveEmptyEntries);
				if (new LoweredSignature(runtime.Image.Platform, columns[1], parameters).FindDifference(placement) is { } difference)
				{
					mistakes.Add($"{method}: {difference}");
				}
				matching++;
				withStructures += method.ArgumentTypes.Append(method.ReturnType).Any(t => t.Kind is ManagedTypeKind.Struct) ? 1 : 0;
			}
			catch (StubException exception)
			{
				unplaced[exception.Message] = unplaced.GetValueOrDefault(exception.Message) + 1;
			}
		}
		report.AppendLine($"{matching - mistakes.Count} of {matching} methods match, {withStructures} of them with structures. {unplaced.Values.Sum()} have no placement:");
		foreach ((string reason, int count) in unplaced.OrderByDescending(p => p.Value).ThenBy(p => p.Key, StringComparer.Ordinal).Take(10))
		{
			report.AppendLine($"  {count} {reason}");
		}
		Write(report);

		await Assert.That(mistakes.Take(20)).IsEmpty();
		await Assert.That(matching).IsPositive();
	}

	[Test]
	[Explicit]
	[NotInParallel(nameof(Cpp2IlApi))]
	public async Task EveryFieldIsWhereTheCompilerPutsIt()
	{
		string[] lines = ReadLines("ASSETRIPPER_RUNTIME_OFFSETS");
		GameRuntime runtime = GetRuntime();
		ILookup<string, TypeDefinition> types = runtime.Model.Context.GetLoadedAssemblies()
			.SelectMany(a => a.Modules)
			.SelectMany(m => m.GetAllTypes())
			.Where(t => t.GenericParameters.Count == 0)
			.ToLookup(t => ToSymbolName(t.Name!), StringComparer.Ordinal);
		List<string> mistakes = [];
		int fields = 0;
		int sizes = 0;
		int unknown = 0;
		foreach (string line in lines)
		{
			string[] columns = line.Split('\t');
			int value = int.Parse(columns[2], CultureInfo.InvariantCulture);
			Match match = StructureName().Match(columns[0]);
			bool isStatic = match.Groups["static"].Success;
			// Two types with the same name in different namespaces cannot be told apart.
			if (!match.Success || types[match.Groups["name"].Value].ToArray() is not [TypeDefinition definition]
				|| runtime.Model.GetManagedType(definition) is not { IsEnum: false, Kind: ManagedTypeKind.Reference or ManagedTypeKind.Struct } type)
			{
				continue;
			}
			if (columns[1] == "-")
			{
				if (type.Kind is ManagedTypeKind.Struct && !isStatic)
				{
					sizes++;
					if (runtime.TypeLayout.GetSize(type) != value)
					{
						mistakes.Add($"{type} has {runtime.TypeLayout.GetSize(type)} bytes instead of {value}");
					}
				}
				continue;
			}
			ImmutableArray<LayoutLeaf>? leaves = isStatic ? runtime.TypeLayout.FindStaticLeaves(type, value, 1)
				: type.Kind is ManagedTypeKind.Reference ? runtime.TypeLayout.FindInstanceLeaves(type, value, 1)
				: runtime.TypeLayout.GetLeaves(type);
			if (leaves is null)
			{
				unknown++;
				continue;
			}
			fields++;
			if (!leaves.Value.Any(l => l.Offset == value && $"___{ToSymbolName(l.Path[0].Name)}" == columns[1]))
			{
				mistakes.Add($"{type} has no field {columns[1]} at {value}");
			}
		}
		Write(new StringBuilder($"{fields} fields and {sizes} sizes compared, {unknown} fields without a known layout"));

		await Assert.That(mistakes.Take(20)).IsEmpty();
		await Assert.That(fields).IsPositive();
	}

	[Test]
	[Explicit]
	[NotInParallel(nameof(Cpp2IlApi))]
	public async Task TheOrderOfTheQuestionsDoesNotMatter()
	{
		GameRuntime first = GetRuntime();
		GameRuntime second = GameRuntime.Create(Cpp2IlApi.CurrentAppContext!)!;
		ulong[] targets = [.. Enum.GetValues<HelperRole>().SelectMany(first.Helpers.GetAll).Select(h => h.Address)];
		ImmutableArray<ulong> methods = ((GameMethods)first.Methods).Addresses;
		foreach (ulong target in targets.Reverse())
		{
			second.Helpers.Find(target);
		}
		Parallel.ForEach(methods.Reverse(), address => second.Methods.GetOwners(address));

		using (Assert.Multiple())
		{
			await Assert.That(second.FoundOffsets.SequenceEqual(first.FoundOffsets)).IsTrue();
			await Assert.That(targets.Where(t => first.Helpers.Find(t) != second.Helpers.Find(t))).IsEmpty();
			await Assert.That(methods.Where(a => !first.Methods.GetOwners(a).Select(m => m.ToString()).SequenceEqual(second.Methods.GetOwners(a).Select(m => m.ToString())))).IsEmpty();
		}
	}

	/// <summary>
	/// The functions that a piece of code without branches calls until it ends.
	/// </summary>
	private static IEnumerable<ulong> FindCalledFunctions(CodeRunReader code, ulong address)
	{
		CodeRun run = code.Read(address);
		for (int i = 0; i < 16 && run.End is CodeRunEnd.Call or CodeRunEnd.Jump or CodeRunEnd.Continues; i++)
		{
			if (run.End is not CodeRunEnd.Continues)
			{
				yield return run.Last.NearBranchTarget;
			}
			run = code.Read(run.End is CodeRunEnd.Jump ? run.Last.NearBranchTarget : run.Next);
		}
	}

	private static GameRuntime GetRuntime()
	{
		foreach (string name in (string[])["ASSETRIPPER_RUNTIME_BINARY", "ASSETRIPPER_RUNTIME_METADATA", "ASSETRIPPER_RUNTIME_VERSION"])
		{
			Skip.Unless(!string.IsNullOrEmpty(Environment.GetEnvironmentVariable(name)), Requirements);
		}
		return SharedRuntime.Value;
	}

	private static GameRuntime LoadRuntime()
	{
		System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(IL2CppManager).TypeHandle);
		Cpp2IlApi.InitializeLibCpp2Il(
			Environment.GetEnvironmentVariable("ASSETRIPPER_RUNTIME_BINARY")!,
			Environment.GetEnvironmentVariable("ASSETRIPPER_RUNTIME_METADATA")!,
			UnityVersion.Parse(Environment.GetEnvironmentVariable("ASSETRIPPER_RUNTIME_VERSION")!),
			false);
		ApplicationAnalysisContext context = Cpp2IlApi.CurrentAppContext!;
		foreach (Cpp2IlProcessingLayer layer in IL2CppManager.DefaultProcessingLayers)
		{
			layer.Process(context);
		}
		IL2CppManager.DefaultOutputFormat.BuildAssemblies(context);
		return GameRuntime.Create(context) ?? throw new InvalidOperationException("The build is not for x86-64.");
	}

	private static string[] ReadLines(string variable)
	{
		string? path = Environment.GetEnvironmentVariable(variable);
		Skip.Unless(!string.IsNullOrEmpty(path), Requirements);
		return File.ReadAllLines(path!);
	}

	private static Dictionary<ulong, List<string>> ReadSymbols()
	{
		Dictionary<ulong, List<string>> result = [];
		foreach (string line in ReadLines("ASSETRIPPER_RUNTIME_SYMBOLS"))
		{
			int tab = line.IndexOf('\t');
			ulong address = ulong.Parse(line.AsSpan(0, tab), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
			if (!result.TryGetValue(address, out List<string>? names))
			{
				names = [];
				result.Add(address, names);
			}
			names.Add(line[(tab + 1)..]);
		}
		return result;
	}

	private static void Write(StringBuilder report)
	{
		TestContext.Current?.Output.WriteLine(report.ToString());
	}

	/// <summary>
	/// The type and method in the symbol of a managed method, or null if it is the symbol of something else.
	/// </summary>
	private static string? GetMethodName(string symbol)
	{
		Match match = MethodSymbol().Match(symbol);
		return match.Success ? match.Groups["name"].Value : null;
	}

	private static string GetSymbolName(ManagedMethod method)
	{
		return $"{ToSymbolName(method.Owner.Definition!.Name!)}_{ToSymbolName(method.Name)}";
	}

	/// <summary>
	/// The name of a type in C++ without its hash. A generic instance is only told apart by the hash.
	/// </summary>
	private static string GetSymbolName(TypeSignature type)
	{
		return type switch
		{
			SzArrayTypeSignature array => $"{GetSymbolName(array.BaseType)}U5BU5D",
			ArrayTypeSignature array => $"{GetSymbolName(array.BaseType)}U5B{string.Concat(Enumerable.Repeat("U2C", array.Rank - 1))}U5D",
			GenericInstanceTypeSignature instance => ToSymbolName(instance.GenericType.Name!),
			_ => ToSymbolName(type.Name!),
		};
	}

	/// <summary>
	/// Writes a name of the metadata as IL2CPP does in C++.
	/// </summary>
	private static string ToSymbolName(string name)
	{
		StringBuilder result = new();
		foreach (char c in name)
		{
			result.Append(char.IsAsciiLetterOrDigit(c) || c is '_' ? c : c is '.' or '`' or '-' ? '_' : $"U{(int)c:X}");
		}
		return result.ToString();
	}

	/// <summary>
	/// The type, the method, the arguments of an instance, a hash, and a mark for code that several instances share.
	/// </summary>
	[GeneratedRegex("^(?<name>.*?)(_Tis.*)?_m[0-9A-F]{40}(_gshared)?$")]
	private static partial Regex MethodSymbol();

	/// <summary>
	/// The variable for a class, a type, a method, a field or a text. The name of a text is the hash of its UTF-16 characters.
	/// </summary>
	[GeneratedRegex("^((?<name>.*?)_t[0-9A-F]{40}(?<kind>_il2cpp_TypeInfo_var|_0_0_0_var)|(?<name>.*?)(_Tis.*)?_m[0-9A-F]{40}(?<kind>_RuntimeMethod_var)|(?<name>.*?)_t[0-9A-F]{40}____.*(?<kind>_FieldInfo_var)|_stringLiteral(?<name>[0-9A-F]{40}))$")]
	private static partial Regex SlotSymbol();

	[GeneratedRegex("^(?<name>.*)_t[0-9A-F]{40}(?<static>_StaticFields)?$")]
	private static partial Regex StructureName();
}
