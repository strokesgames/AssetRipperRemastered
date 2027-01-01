using AsmResolver.DotNet;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Execution;

/// <summary>
/// Running two versions of the same source, one of which has a mistake.
/// </summary>
internal class ExecutionComparisonTests
{
	private const int Runs = 200;

	/// <summary>
	/// Enough for 20 runs that never end. A limit of the time would give other results on a busy machine.
	/// </summary>
	private const int StepLimit = 400_000;

	private const string EngineSource = """
		using System;
		using System.Runtime.CompilerServices;
		namespace Machine
		{
			public struct Point { public float x; public float y; public Point(float x, float y) { this.x = x; this.y = y; } }
			public class Part
			{
				private IntPtr address;
				public Point Position { get { GetPosition(out Point result); return result; } set { SetPosition(ref value); } }
				[MethodImpl(MethodImplOptions.InternalCall)] private extern void GetPosition(out Point result);
				[MethodImpl(MethodImplOptions.InternalCall)] private extern void SetPosition(ref Point value);
				[MethodImpl(MethodImplOptions.InternalCall)] public static extern Part Find(string name);
				[MethodImpl(MethodImplOptions.InternalCall)] public extern int Count(object owner);
			}
		}
		""";

	private const string Source = """
		using System;
		using System.Collections.Generic;
		using System.Threading.Tasks;
		using Machine;
		namespace Sample
		{
			public struct Meter
			{
				public int value;
				public float rate;
				public void Add(ref Meter other) { ADD }
			}
			public abstract class Unit
			{
				public static readonly List<int> known = new List<int>();
				public static int shared;
				public int count;
				public Unit next;
				public Meter meter;
				public int[] numbers;
				public object[] things;
				public List<int> list;
				public Func<int, bool> filter;
				public string text;
				public Part part;
				public virtual int Run(int x, int y) { RUN }
				public void Reference(ref int x, ref int y, out Meter z) { z = default; REFERENCE }
				public ref int Place(bool x) { PLACE }
				public T Generic<T>(T x, bool y) { return y ? x : default; }
				public int Constrained<T>(T x) where T : Unit { return x.count; }
				public IEnumerator<int> Iterate(int x) { ITERATE }
				public async Task<int> Wait(int x) { WAIT }
				public int Collect(Ring x) { COLLECT }
				public IEnumerable<object> IterateObjects(int x) { yield return Iterate(x); yield return this; }
				public U Table<T, U>(Dictionary<T, U> x, T y) where T : class, IComparable where U : struct, IFormattable { CONSTRAINED }
			}
			public class Ring : System.Collections.ObjectModel.Collection<Ring>
			{
				public Ring other;
			}
			public class Worker : Unit
			{
				public override int Run(int x, int y) { return 0; }
			}
		}
		""";

	/// <summary>
	/// The original statements first, then the ones that take their place.
	/// </summary>
	public static IEnumerable<(string Before, string After)> GetMistakes()
	{
		yield return ("return x < y ? 1 : 2;", "return x <= y ? 1 : 2;");
		yield return ("return x < y ? 1 : 2;", "return (uint)x < (uint)y ? 1 : 2;");
		yield return ("return x / 4;", "return x >> 2;");
		yield return ("return x == 123456 ? 1 : 2;", "return 2;");
		yield return ("return text == \"seldom\" ? 1 : 2;", "return 2;");
		yield return ("count = 1; next.count = 2; return 0;", "next.count = 2; count = 1; return 0;");
		yield return ("int old = next.count; count = 7; return old;", "count = 7; return next.count;");
		yield return ("Meter copy = meter; copy.value = 3; return copy.value;", "meter.value = 3; return meter.value;");
		yield return ("for (int i = 0; i < numbers.Length; i++) { numbers[i] = i; } return 0;", "for (int i = 1; i < numbers.Length; i++) { numbers[i] = i; } return 0;");
		yield return ("int s = 0; for (int i = 0; i < 5; i++) { if (i == x) { continue; } s += i; } return s;", "int s = 0; for (int i = 0; i < 5; i++) { if (i == x) { break; } s += i; } return s;");
		yield return ("int s = 0; for (int i = 0; i < list.Count; i++) { s += list[i]; } return s;", "return list.Count;");
		yield return ("return filter(x) && filter(y) ? 1 : 0;", "return filter(x) & filter(y) ? 1 : 0;");
		yield return ("return filter(x) ? 1 : 0;", "return filter(y) ? 1 : 0;");
		yield return ("numbers = new int[2]; return 0;", "numbers = numbers == null ? new int[2] : numbers; return 0;");
		yield return ("next = new Worker(); return 0;", "next = this; return 0;");
		yield return ("shared += x; return 0;", "shared -= x; return 0;");
		yield return ("known.Add(x); return 0;", "known.Add(y); return 0;");
		yield return ("if (text == \"red\") { throw new InvalidOperationException(\"a\"); } return 0;", "if (text == \"red\") { throw new InvalidOperationException(\"b\"); } return 0;");
		yield return ("meter.rate = -meter.rate; return 0;", "meter.rate = 0f - meter.rate; return 0;");
		yield return ("return meter.rate < 1f ? 1 : 2;", "return !(meter.rate >= 1f) ? 1 : 2;");
		yield return ("int v = numbers[x]; count = 1; return v;", "count = 1; return numbers[x];");
		yield return ("things[x & 1] = this; return 0;", "if (things.Length > (x & 1)) { things[x & 1] = this; } return 0;");
		yield return ("Part a = Part.Find(\"a\"); Part b = Part.Find(\"b\"); return 0;", "Part b = Part.Find(\"b\"); Part a = Part.Find(\"a\"); return 0;");
		yield return ("Point p = part.Position; p.x += 1f; part.Position = p; return 0;", "Point p = part.Position; p.y += 1f; part.Position = p; return 0;");
		yield return ("return part.Count(this);", "return part.Count(next);");
		yield return ("count = part.Count(this); return 0;", "part.Count(this); return 0;");
	}

	/// <summary>
	/// Nothing of an iterator runs before somebody asks for its values.
	/// </summary>
	[Test]
	[Arguments("for (int i = 0; i < 3; i++) { yield return i; }", "for (int i = 0; i < 4; i++) { yield return i; }")]
	[Arguments("for (int i = 0; i < 3; i++) { yield return i; }", "yield return 0; yield return 1; yield return 3;")]
	[Arguments("yield return 1; count = 5; yield return 2;", "count = 5; yield return 1; yield return 2;")]
	[Arguments("yield return x; numbers[0] = 1; yield return 2;", "yield return x; yield return 2;")]
	[Arguments("if (x < 0) { yield break; } yield return count;", "if (x <= 0) { yield break; } yield return count;")]
	public async Task AnIteratorRunsToItsEnd(string before, string after)
	{
		ExecutionResult same = await Compare("ITERATE", before, before, "Iterate");
		ExecutionResult different = await Compare("ITERATE", before, after, "Iterate");
		ExecutionResult inside = await Compare("ITERATE", before, after, "IterateObjects");

		using (Assert.Multiple())
		{
			await Assert.That(same.Difference).IsNull();
			await Assert.That(same.Finished).IsGreaterThan(0);
			await Assert.That(different.Difference).IsNotNull();
			await Assert.That(inside.Difference).IsNotNull().Because("the iterator is a value of another one");
		}
	}

	/// <summary>
	/// What comes behind an <c>await</c> runs when the method has returned, and always at the same time.
	/// </summary>
	[Test]
	[Arguments("await Task.Yield(); count = x; return x;", "await Task.Yield(); count = x + 1; return x;")]
	[Arguments("await Task.Yield(); return x;", "await Task.Yield(); return x + 1;")]
	[Arguments("count = 1; await Task.Yield(); next.count = 2; await Task.Yield(); return count;", "await Task.Yield(); next.count = 2; count = 1; await Task.Yield(); return count;")]
	public async Task WhatAMethodDoesLaterRunsToo(string before, string after)
	{
		ExecutionResult same = await Compare("WAIT", before, before, "Wait");
		ExecutionResult different = await Compare("WAIT", before, after, "Wait");

		using (Assert.Multiple())
		{
			await Assert.That(same.Difference).IsNull();
			await Assert.That(same.Finished).IsEqualTo(Runs);
			await Assert.That(different.Difference).IsNotNull();
		}
	}

	[Test]
	[MethodDataSource(nameof(GetMistakes))]
	public async Task AMistakeIsNoticed(string before, string after)
	{
		ExecutionResult same = await Compare("RUN", before, before);
		ExecutionResult different = await Compare("RUN", before, after);

		using (Assert.Multiple())
		{
			await Assert.That(same.Difference).IsNull();
			await Assert.That(same.Verdict).IsEqualTo(ExecutionVerdict.TheSame).Because($"{string.Join(' ', same.FirstMissing)} did not run");
			await Assert.That(different.Difference).IsNotNull();
		}
	}

	/// <summary>
	/// These mistakes only show if two references lead to the same place, or a reference leads to a field of the object.
	/// </summary>
	[Test]
	[Arguments("REFERENCE", "Reference", "int old = x; x = y; y = old;", "x ^= y; y ^= x; x ^= y;")]
	[Arguments("REFERENCE", "Reference", "int old = count; x = 5; count = old;", "x = 5;")]
	[Arguments("REFERENCE", "Reference", "z.value = x;", "")]
	[Arguments("ADD", "Add", "value += other.value; rate += other.value;", "int v = other.value; value += v; rate += v;")]
	[Arguments("PLACE", "Place", "return ref x ? ref count : ref meter.value;", "return ref x ? ref count : ref numbers[0];")]
	[Arguments("PLACE", "Place", "return ref count;", "int[] copy = { count }; return ref copy[0];")]
	public async Task AWrongPlaceIsNoticed(string part, string name, string before, string after)
	{
		ExecutionResult same = await Compare(part, before, before, name);
		ExecutionResult different = await Compare(part, before, after, name);

		using (Assert.Multiple())
		{
			await Assert.That(same.Verdict).IsEqualTo(ExecutionVerdict.TheSame);
			await Assert.That(different.Difference).IsNotNull();
		}
	}

	[Test]
	[Arguments("while (true) { count++; }", ExecutionVerdict.NeverFinished)]
	[Arguments("return Deep(x); static int Deep(int z) { return Deep(z + 1) + 1; }", ExecutionVerdict.NeverFinished)]
	[Arguments("return Tree(60 + (x & 1)); static int Tree(int z) { return z < 2 ? 1 : Tree(z - 1) + Tree(z - 2); }", ExecutionVerdict.NeverFinished)]
	[Arguments("throw new InvalidOperationException();", ExecutionVerdict.AlwaysThrows)]
	[Arguments("for (int i = 0; i < 1000; i++) { System.Threading.Thread.Sleep(5); } return 0;", ExecutionVerdict.NeverFinished)]
	[Arguments("return new int[(x & 1) + 5000000].Length;", ExecutionVerdict.NeverFinished)]
	[Arguments("return Peek(x); static unsafe int Peek(int z) { byte* p = (byte*)z; return *p; }", ExecutionVerdict.NeverStarted)]
	[Arguments("return (x & 1) == 2 ? count : 3;", ExecutionVerdict.PartlyTheSame)]
	[Arguments("int s = 0; for (int i = x; i < y; i++) { s += i; } return s;", ExecutionVerdict.TheSame)]
	public async Task CodeThatDidNotRunIsNotTheSame(string code, ExecutionVerdict verdict)
	{
		ExecutionResult result = await Compare("RUN", code, code);

		using (Assert.Multiple())
		{
			await Assert.That(result.Difference).IsNull();
			await Assert.That(result.Verdict).IsEqualTo(verdict);
		}
	}

	[Test]
	[Arguments("Generic", 4)]
	[Arguments("Constrained", 1)]
	[Arguments("Table", 2)]
	public async Task GenericMethodsRunWithTypesThatFit(string name, int instances)
	{
		const string Code = "return x.TryGetValue(y, out U z) ? z : default;";
		ExecutionResult result = await Compare("CONSTRAINED", Code, Code, name);

		using (Assert.Multiple())
		{
			await Assert.That(result.Verdict).IsEqualTo(ExecutionVerdict.TheSame);
			// One choice of types gives at most this many runs, so more of them need another choice.
			await Assert.That(result.Finished).IsGreaterThan((instances - 1) * Runs);
		}
	}

	[Test]
	public async Task AMistakeInAGenericMethodIsNoticed()
	{
		ExecutionResult result = await Compare("CONSTRAINED", "return x.TryGetValue(y, out U z) ? z : default;", "return x[y];", "Table");

		await Assert.That(result.Difference).IsNotNull();
	}

	/// <summary>
	/// The class library keeps the values of such a collection in another one, which must never be the collection itself.
	/// </summary>
	[Test]
	public async Task ACollectionNeverContainsItself()
	{
		ExecutionResult result = await Compare("COLLECT", "return x == null ? 0 : x.Count;", "return x == null ? 0 : x.Count + 1;", "Collect");

		await Assert.That(result.Difference).IsNotNull();
	}

	/// <summary>
	/// Compares a build of the source with a copy that has another body.
	/// </summary>
	private static async Task<ExecutionResult> Compare(string part, string before, string after, string name = "Run")
	{
		string folder = Path.Combine(Path.GetTempPath(), "AssetRipperTests", $"{nameof(ExecutionComparisonTests)}_{Guid.NewGuid():N}");
		string runtime = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
		string engine = Path.Combine(folder, "engine");
		string[] references = [.. new[] { "System.Runtime", "System.Collections", "System.Private.CoreLib" }.Select(n => Path.Combine(runtime, $"{n}.dll"))];
		try
		{
			await Assert.That(await SourceCompiler.Compile(EngineSource, references, engine, "Machine")).IsEmpty();
			foreach ((string build, string code) in ((string, string)[])[("before", before), ("after", after)])
			{
				await Assert.That(await SourceCompiler.Compile(GetSource(part, code), [.. references, Path.Combine(engine, "Machine.dll")], Path.Combine(folder, build), "Sample")).IsEmpty();
			}
			ModuleDefinition original = ModuleDefinition.FromFile(Path.Combine(folder, "before", "Sample.dll"));
			ModuleDefinition changed = ModuleDefinition.FromFile(Path.Combine(folder, "before", "Sample.dll"));
			ModuleDefinition other = ModuleDefinition.FromFile(Path.Combine(folder, "after", "Sample.dll"));
			MethodDefinition method = Find(changed, name);
			BodyTransplanter transplanter = new(changed);
			transplanter.Replace(method, Find(other, name).CilMethodBody!);
			Dictionary<string, MethodDefinition> parts = changed.GetAllTypes().Where(t => SourceNames.IsStateMachine(t)).SelectMany(t => t.Methods).ToDictionary(m => m.FullName, StringComparer.Ordinal);
			foreach (MethodDefinition changedPart in other.GetAllTypes().Where(t => SourceNames.IsStateMachine(t)).SelectMany(t => t.Methods))
			{
				transplanter.Replace(parts[changedPart.FullName], changedPart.CilMethodBody!);
			}
			return new ExecutionComparison(original, changed, engine, TimeSpan.MaxValue, StepLimit).Compare(method, Runs);
		}
		finally
		{
			Directory.Delete(folder, true);
		}
	}

	/// <summary>
	/// Divisions of the form that native compilers write, right ones and ones that are wrong for few numbers.
	/// </summary>
	[Test]
	[Arguments("int", "x / 10", "(int)(x * 0x66666667L >> 34) - (x >> 31)", true)]
	[Arguments("int", "x / 10", "(int)(x * 0x66666666L >> 34) - (x >> 31)", false)]
	[Arguments("short", "x / 4", "(x + (x >> 15 & 3)) >> 2", true)]
	[Arguments("uint", "x / 3", "(uint)((ulong)x * 0xAAAAAAAB >> 33)", true)]
	[Arguments("uint", "x / 3", "(uint)((ulong)x * 0xAAAAAAAC >> 33)", false)]
	[Arguments("short", "x / 3", "x * 21846 >> 16", false)]
	[Arguments("float", "x < 3f ? 1 : 0", "x >= 3f ? 0 : 1", false)]
	[Arguments("long", "x / 16", "(x + (x >> 63 & 15)) >> 4", true)]
	[Arguments("long", "x / 16", "x >> 4", false)]
	public async Task EveryValueOfAnArgumentIsTried(string type, string before, string after, bool isSame)
	{
		string folder = Path.Combine(Path.GetTempPath(), "AssetRipperTests", $"{nameof(ExecutionComparisonTests)}_{Guid.NewGuid():N}");
		string runtime = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
		string result = type == "float" ? "int" : type == "short" ? "int" : type;
		try
		{
			string source = $"public class C {{ public int state; public {result} A({type} x) {{ return unchecked({before}); }} public {result} B({type} x) {{ return unchecked({after}); }} public {result} D({type} x) {{ return ({result})(x + state); }} public {result} E({type} x) {{ {result} s = 0; for ({type} i = 0; i < x; i++) {{ s++; }} return s; }} }}";
			await Assert.That(await SourceCompiler.Compile(source, [Path.Combine(runtime, "System.Runtime.dll"), Path.Combine(runtime, "System.Private.CoreLib.dll")], folder, "Sample")).IsEmpty();
			ModuleDefinition module = ModuleDefinition.FromFile(Path.Combine(folder, "Sample.dll"));
			MethodDefinition a = Find(module, "A");
			MethodDefinition b = Find(module, "B");
			MethodDefinition d = Find(module, "D");
			MethodDefinition e = Find(module, "E");
			using (Assert.Multiple())
			{
				await Assert.That(NumberFunctionComparison.IsNumberFunction(a, a.CilMethodBody!)).IsTrue();
				await Assert.That(NumberFunctionComparison.IsNumberFunction(b, b.CilMethodBody!)).IsTrue();
				await Assert.That(NumberFunctionComparison.IsNumberFunction(d, d.CilMethodBody!)).IsFalse();
				await Assert.That(NumberFunctionComparison.IsNumberFunction(e, e.CilMethodBody!)).IsFalse();
				await Assert.That(NumberFunctionComparison.FindDifference(a, a.CilMethodBody!, b.CilMethodBody!) is null).IsEqualTo(isSame);
			}
		}
		finally
		{
			Directory.Delete(folder, true);
		}
	}

	private static string GetSource(string part, string code)
	{
		(string Name, string Code)[] parts = [("RUN", "return 0;"), ("REFERENCE", ""), ("ADD", ""), ("PLACE", "return ref count;"), ("CONSTRAINED", "return default;"), ("ITERATE", "yield break;"), ("WAIT", "await Task.Yield(); return 0;"), ("COLLECT", "return 0;")];
		return parts.Aggregate(Source, (s, p) => s.Replace(p.Name, p.Name == part ? code : p.Code, StringComparison.Ordinal));
	}

	private static MethodDefinition Find(ModuleDefinition module, string name)
	{
		return module.GetAllTypes().SelectMany(t => t.Methods).First(m => m.Name == name);
	}
}
