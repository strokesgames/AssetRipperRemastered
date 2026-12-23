using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Serialized;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.StateMachines;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.StateMachines;

/// <summary>
/// Iterators as the C# compiler of the SDK writes them.
/// </summary>
internal sealed class CompiledIterators
{
	/// <summary>
	/// The names of the iterators in <see cref="Source"/> that have no <c>finally</c>.
	/// </summary>
	public static readonly string[] Names = ["Three", "Never", "One", "CountTo", "Evens", "Steps", "Break", "Chain", "Search", "Find", "Repeat", "Mixed", "Parts", "Lambda", "Lambdas", "Wait", "Generic"];

	private const string Source = """
		using System.Collections;
		using System.Collections.Generic;

		public struct Place { public int x; public float y; }

		public class Sample
		{
			public int count;
			public int[] numbers;
			public Sample next;
			public Place place;
			public Dictionary<string, int> table;

			public static void Take(int x) { }
			public static bool Ask(object x) { return x != null; }

			public IEnumerable<int> Three() { yield return 1; yield return 2; yield return 3; }
			public IEnumerator Never() { Take(1); yield break; }
			public IEnumerator One() { yield return null; }
			public IEnumerable<int> CountTo(int n) { for (int i = 0; i < n; i++) { yield return i; } }
			public IEnumerable<int> Evens() { foreach (int x in numbers) { if ((x & 1) == 0) { yield return x; } } }
			public IEnumerator Steps(int n) { Take(1); yield return null; for (int i = 0; i < n; i++) { count += i; yield return null; } Take(2); }
			public IEnumerator Break(int x) { if (x < 0) { yield break; } count = x; yield return x; count = 0; }
			public IEnumerable<Sample> Chain() { for (Sample i = this; i != null; i = i.next) { yield return i; } }
			public IEnumerator Search(string x) { int found; while (!table.TryGetValue(x, out found)) { yield return x; } Take(found); }
			public static IEnumerator Find(Sample x, bool isDeep) { while (x != null && Ask(x)) { x = isDeep ? x.next : null; yield return x; } }
			public IEnumerator Repeat() { while (true) { yield return null; yield return this; } }
			public IEnumerator Mixed(int x) { switch (x) { case 1: yield return 1; break; case 2: yield return 2; goto case 1; case 5: yield break; default: Take(x); break; } yield return Ask(x); }
			public IEnumerator Parts(float x) { Place p = default; p.y = x; yield return null; place = p; p.x++; yield return p; place.x = p.x; }
			public IEnumerator Lambda(int x) { int n = x; yield return new System.Func<int>(() => n + count); n++; yield return n; }
			public IEnumerator Lambdas(int[] all) { for (int i = 0; i < all.Length; i++) { int n = all[i]; yield return new System.Func<int>(() => n); } }
			public IEnumerator Wait() { while (count < 5) { yield return null; } }
			public IEnumerator Guarded(IEnumerable<int> all) { foreach (int x in all) { yield return x; } }
			public IEnumerable<T> Generic<T>(T x, int n) { for (int i = 0; i < n; i++) { yield return x; } }
			public int Local() { IEnumerator<int> Next(int x) { yield return x; } return Next(count).MoveNext() ? 1 : 0; }
			public int NoIterator() { return 1; }
		}
		""";

	private static readonly Lazy<Task<byte[]>> Library = new(Compile);

	private readonly TypeDefinition type;

	private CompiledIterators(TypeDefinition type)
	{
		this.type = type;
	}

	/// <summary>
	/// Loads the iterators. Every caller can change them.
	/// </summary>
	public static async Task<CompiledIterators> Create()
	{
		string runtime = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
		AssemblyDefinition coreLibrary = AssemblyDefinition.FromFile(Path.Combine(runtime, "System.Private.CoreLib.dll"), new ModuleReaderParameters(), false);
		RuntimeContext context = new(DotNetRuntimeInfo.NetCoreApp(Environment.Version.Major, 0), (bool?)null, coreLibrary, null, [runtime]);
		AssemblyDefinition sample = context.LoadAssembly(await Library.Value);
		return new CompiledIterators(sample.ManifestModule!.TopLevelTypes.Single(t => t.Name == "Sample"));
	}

	private static async Task<byte[]> Compile()
	{
		string folder = Path.Combine(Path.GetTempPath(), "AssetRipperTests", $"{nameof(CompiledIterators)}_{Guid.NewGuid():N}");
		try
		{
			string runtime = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
			string[] references = ["System.Runtime.dll", "System.Private.CoreLib.dll"];
			List<string> errors = await SourceCompiler.Compile(Source, references.Select(r => Path.Combine(runtime, r)), folder, "Sample");
			if (errors.Count > 0)
			{
				throw new InvalidOperationException(string.Join('\n', errors));
			}
			return await File.ReadAllBytesAsync(Path.Combine(folder, "Sample.dll"));
		}
		finally
		{
			Directory.Delete(folder, true);
		}
	}

	/// <summary>
	/// The method whose source is an iterator.
	/// </summary>
	public MethodDefinition GetStart(string name)
	{
		return type.Methods.Single(m => m.Name == name);
	}

	/// <summary>
	/// The class of an iterator.
	/// </summary>
	public TypeDefinition GetClass(string name)
	{
		return type.NestedTypes.Single(t => t.Name!.Value.StartsWith($"<{name}>d__", StringComparison.Ordinal));
	}

	/// <summary>
	/// The classes of all iterators, also of local functions.
	/// </summary>
	public IEnumerable<TypeDefinition> Classes => type.NestedTypes.Where(t => SourceNames.IsStateMachine(t));

	/// <summary>
	/// The code of the <c>MoveNext</c> of an iterator.
	/// </summary>
	public CilInstructionCollection GetCode(string name)
	{
		CilMethodBody body = GetClass(name).Methods.Single(m => m.Name == "MoveNext").CilMethodBody!;
		body.Instructions.ExpandMacros();
		return body.Instructions;
	}

	/// <summary>
	/// Finishes an iterator whose methods all have their bodies.
	/// </summary>
	public (IteratorOutcome? Outcome, string? Problem) Finish(string name)
	{
		IteratorOutcome? outcome = IteratorFinisher.Finish(GetStart(name), m => true, out string? problem);
		return (outcome, problem);
	}

	/// <summary>
	/// The number of the first instruction that stores a number to a field, which is the one that loads the object.
	/// </summary>
	public static int FindStore(CilInstructionCollection code, string field, int? number = null)
	{
		return Enumerable.Range(0, code.Count).First(i => code[i].OpCode.Code is CilCode.Stfld && code[i].Operand is IFieldDescriptor { Name.Value: { } name } && name == field && (number is null || (code[i - 1].IsLdcI4() && code[i - 1].GetLdcI4Constant() == number)));
	}
}
