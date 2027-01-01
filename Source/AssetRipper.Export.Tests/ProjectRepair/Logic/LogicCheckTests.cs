using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.UnityProjects.ProjectRepair.Logic;

namespace AssetRipper.Export.Tests.ProjectRepair.Logic;

/// <summary>
/// Changes of what a method does have to be found, and everything that only a compiler decides must not count as one.
/// </summary>
internal class LogicCheckTests
{
	/// <summary>
	/// What all the methods below work with.
	/// </summary>
	private const string Members = """
			public int health;
			public string title;
			public Unit other;
			public static int total;
			public static void Set(int value) { total = value; }
			public static void Log(int value) { total += value; }
			public static void Log(long value) { total -= (int)value; }
			public static void Log(string value) { total += value.Length; }
			public static float Speed(float factor = 2f) { return factor * total; }
			public static int Apply(System.Func<int, int> function, int value) { return function(value); }
			public static int Count(int[] values) { return values.Length; }
			[System.Runtime.CompilerServices.CompilerGenerated] private static System.Func<int, int> kept;
			private static event System.Func<int, int> changed;
			public virtual int Cost() { return 1; }
			public int Size() { return 10; }
			private static System.Func<int, int> filled;
			private static System.Func<int, int> asked;
			private static int Six(int x) { return x * 6; }
			private static void Later(System.Action action) { total++; action(); }
			public bool Find(int key, out Unit unit) { unit = key > total ? other : null; return key > health; }
			public Unit Next { get { return other; } }
		""";

	/// <summary>
	/// The source of the game and what the scripts say. The two do not do the same.
	/// </summary>
	private static readonly (string Name, string Before, string After)[] Changes =
	[
		("Constant", "int Constant(int points) { if (points > 100) { return 2; } return 1; }", "int Constant(int points) { if (points > 100) { return 3; } return 1; }"),
		("Overload", "void Overload() { Log(health); }", "void Overload() { Log((long)health); }"),
		("Branch", "int Branch(int points) { if (points > 100) { return 2; } return 1; }", "int Branch(int points) { if (points <= 100) { return 2; } return 1; }"),
		("Call", "void Call() { Log(1); Log(health); }", "void Call() { Log(health); }"),
		("Order", "void Order() { Set(1); Set(health); }", "void Order() { Set(health); Set(1); }"),
		("DefaultValue", "float DefaultValue() { return Speed(); }", "float DefaultValue() { return Speed(default(float)); }"),
		("Hidden", "int Hidden(Special s) { return s.Size(); }", "int Hidden(Special s) { return ((Unit)s).Size(); }"),
		("Virtual", "int Virtual() { return Cost(); }", "int Virtual() { return Size(); }"),
		("Field", "int Field() { return other.health; }", "int Field() { return health; }"),
		("Text", "void Text() { Log(\"door\"); }", "void Text() { Log(\"window\"); }"),
		("Format", "string Format(string a) { return string.Format(\"{0}: {1}\", a, title); }", "string Format(string a) { return title + \": \" + a; }"),
		("Number", "string Number() { return string.Format(\"{0:X} \", health); }", "string Number() { return health + \" \"; }"),
		("Emptied", "int Emptied() { return health * 2; }", "int Emptied() { return 0; }"),
		("Event", "int Event(int v) { System.Func<int, int> f = changed; if (f == null) { f = x => x * 5; changed = f; } return Apply(f, v); }", "int Event(int v) { return Apply(x => x * 5, v); }"),
		("Found", "Unit Found(int key) { Unit u; if (Find(key, out u)) { return u; } return null; }", "Unit Found(int key) { Unit u; if (Find(key, out u)) { return null; } return u; }"),
		("FoundTwice", "int FoundTwice(int key) { Unit u; Find(key, out u); Unit w; Find(key + 1, out w); return u == null ? 1 : w == null ? 2 : 3; }", "int FoundTwice(int key) { Unit u; Find(key, out u); Unit w; Find(key + 1, out w); return w == null ? 1 : u == null ? 2 : 3; }"),
		("AskedAgain", "int AskedAgain(int v) { System.Func<int, int> f = asked; if (f == null) { f = new System.Func<int, int>(Six); asked = f; } return Apply(f, v) + (asked == null ? 1 : 2); }", "int AskedAgain(int v) { System.Func<int, int> f = asked; if (f == null) { f = new System.Func<int, int>(Six); asked = f; } return Apply(f, v) + (asked == null ? 1 : 3); }"),
		("FilledLater", "int FilledLater(int v) { System.Func<int, int> f = asked; if (f == null) { f = new System.Func<int, int>(Six); asked = f; Log(1); } return Apply(f, v); }", "int FilledLater(int v) { return Apply(new System.Func<int, int>(Six), v); }"),
		("LockedOther", "void LockedOther() { lock (other) { Log(health); } }", "void LockedOther() { lock (this) { Log(health); } }"),
		("Capture", "int Capture(int v) { int limit = health; return Apply(x => x + limit, v); }", "int Capture(int v) { int limit = total; return Apply(x => x + limit, v); }"),
		("Steps", "System.Collections.Generic.IEnumerable<int> Steps(int n) { for (int i = 0; i < n; i++) { yield return i; } Log(n); }",
			"System.Collections.Generic.IEnumerable<int> Steps(int n) { for (int i = 0; i < n; i++) { yield return i; } }"),
		("Swapped", "System.Collections.Generic.IEnumerable<int> Swapped(bool b) { if (b) { yield return 1; Log(1); } else { yield return 2; Log(2); } }",
			"System.Collections.Generic.IEnumerable<int> Swapped(bool b) { if (!b) { yield return 2; Log(1); } else { yield return 1; Log(2); } }"),
	];

	/// <summary>
	/// The same, but both do the same.
	/// </summary>
	private static readonly (string Name, string Before, string After)[] Freedoms =
	[
		("FormatOfTexts", "string FormatOfTexts(string a) { return string.Format(\"{0}: {1}\", a, title); }", "string FormatOfTexts(string a) { return a + \": \" + title; }"),
		("FormatWithArray", "string FormatWithArray(string a) { return string.Format(\"{0}{1}{2}{3}!\", a, title, a, title); }", "string FormatWithArray(string a) { return string.Concat(new string[] { a, title, a, title, \"!\" }); }"),
		("NumberInText", "string NumberInText() { return string.Concat((object)\"health \", (object)health); }", "string NumberInText() { return \"health \" + health.ToString(); }"),
		("NumbersInText", "string NumbersInText() { return string.Concat(new object[] { health, \"/\", total, '%', 1.5f }); }", "string NumbersInText() { return health.ToString() + \"/\" + total.ToString() + '%'.ToString() + 1.5f.ToString(); }"),
		("ObjectInText", "string ObjectInText() { return string.Concat((object)\"next \", (object)other); }", "string ObjectInText() { return \"next \" + (other == null ? null : other.ToString()); }"),
		("Creation", "Unit Creation() { return System.Activator.CreateInstance<Unit>(); }", "Unit Creation() { return new Unit(); }"),
		("Address", "System.IntPtr Address(int v) { return new System.IntPtr(v); }", "System.IntPtr Address(int v) { return (System.IntPtr)v; }"),
		("Closure", "int Closure(int v) { { int limit; Log(1); limit = health; return Apply(x => x + limit, v); } }", "int Closure(int v) { Log(1); { int limit = health; return Apply(x => x + limit, v); } }"),
		("Cached", "int Cached(int v) { return Apply(x => x * 3, v); }", "int Cached(int v) { return Apply(new System.Func<int, int>(x => x * 3), v); }"),
		("NothingInArray", "int NothingInArray() { return Count(new int[0]); }", "int NothingInArray() { return Count(System.Array.Empty<int>()); }"),
		("KeptByHand", "int KeptByHand(int v) { System.Func<int, int> f = kept; if (f == null) { f = x => x * 5; kept = f; } return Apply(f, v); }", "int KeptByHand(int v) { return Apply(x => x * 5, v); }"),
		("OneVariableForTwo", "int OneVariableForTwo(int key) { Unit u; Find(key, out u); int a = u == null ? 1 : 2; Find(key + 1, out u); return a + (u == null ? 3 : 4); }", "int OneVariableForTwo(int key) { Unit w; Unit u; Find(key, out u); int a = u == null ? 1 : 2; Find(key + 1, out w); return a + (w == null ? 3 : 4); }"),
		("NullableInText", "string NullableInText() { return string.Concat((object)\"n \", (object)(int?)health); }", "string NullableInText() { return \"n \" + health; }"),
		("Locked", "void Locked() { System.Threading.Monitor.Enter(other); try { Log(health); } finally { System.Threading.Monitor.Exit(other); } }", "void Locked() { bool taken = false; try { System.Threading.Monitor.Enter(other, ref taken); Log(health); } finally { if (taken) { System.Threading.Monitor.Exit(other); } } }"),
		("Waiting", "void Waiting() { if (title == null) { Later(new System.Action(Waiting)); } else { Log(1); } }", "void Waiting() { if (title != null) { Log(1); return; } Later(new System.Action(Waiting)); }"),
		("KeptWithoutMark", "int KeptWithoutMark(int v) { System.Func<int, int> f = filled; if (f == null) { f = new System.Func<int, int>(Six); filled = f; } return Apply(f, v); }", "int KeptWithoutMark(int v) { return Apply(new System.Func<int, int>(Six), v); }"),
		("Elements", "int Elements() { int[] v = new int[4]; v[0] = 5; v[1] = 0; v[2] = 7; v[3] = 9; return Count(v); }", "int Elements() { return Count(new int[] { 5, 0, 7, 9 }); }"),
		("Computed", "float Computed(float v) { float a = 200f; float b = 255f; return v * (a / b); }", "float Computed(float v) { return v * (200f / 255f); }"),
		("OnNewList", "System.Collections.Generic.List<int> OnNewList() { System.Collections.Generic.List<int> l = new(); ((System.Collections.Generic.ICollection<int>)l).Add(4); return l; }", "System.Collections.Generic.List<int> OnNewList() { return new System.Collections.Generic.List<int> { 4 }; }"),
		("KnownBranch", "string KnownBranch(bool b) { return string.Concat((object)\"is \", (object)b); }", "string KnownBranch(bool b) { return \"is \" + (b ? true : false).ToString(); }"),
		("PassedOn", "void PassedOn() { try { Log(health); } catch { throw; } }", "void PassedOn() { Log(health); }"),
		("Operands", "int Operands(int a) { int b = health; return a + b; }", "int Operands(int a) { return health + a; }"),
		("OtherStates", "System.Collections.Generic.IEnumerable<int> OtherStates(bool b) { if (b) { yield return 1; Log(1); } else { yield return 2; Log(2); } yield return 3; }",
			"System.Collections.Generic.IEnumerable<int> OtherStates(bool b) { if (!b) { yield return 2; Log(2); } else { yield return 1; Log(1); } yield return 3; }"),
		("MoreStates", "System.Collections.Generic.IEnumerable<int> MoreStates(bool b) { if (b) { Log(1); } else { Log(2); } yield return 0; Log(3); }",
			"System.Collections.Generic.IEnumerable<int> MoreStates(bool b) { if (b) { Log(1); yield return 0; } else { Log(2); yield return 0; } Log(3); }"),
		("Finished", "System.Collections.Generic.IEnumerable<int> Finished(bool b) { if (b) { yield return 1; } try { yield return health; Log(1); } finally { Log(2); } }",
			"System.Collections.Generic.IEnumerable<int> Finished(bool b) { if (!b) { } else { yield return 1; } try { int h = health; yield return h; Log(1); } finally { Log(2); } }"),
	];

	private static readonly Lazy<Task<IReadOnlyList<MethodLogic>>> changed = new(() => Check(Changes));
	private static readonly Lazy<Task<IReadOnlyList<MethodLogic>>> free = new(() => Check(Freedoms));

	public static IEnumerable<string> GetChanges()
	{
		return Changes.Select(c => c.Name);
	}

	public static IEnumerable<string> GetFreedoms()
	{
		return Freedoms.Select(c => c.Name);
	}

	[Test]
	[MethodDataSource(nameof(GetChanges))]
	public async Task AChangeIsFound(string name)
	{
		MethodLogic[] answers = [.. (await changed.Value).Where(a => a.Method.Contains(name, StringComparison.Ordinal) && a.Key.Token != 0)];

		await Assert.That(answers.Where(a => a.Result is LogicResult.Different)).IsNotEmpty().Because(Describe(answers));
	}

	[Test]
	[MethodDataSource(nameof(GetFreedoms))]
	public async Task WhatACompilerDecidesIsNoChange(string name)
	{
		MethodLogic[] answers = [.. (await free.Value).Where(a => a.Method.Contains(name, StringComparison.Ordinal) && a.Key.Token != 0)];

		using (Assert.Multiple())
		{
			await Assert.That(answers).IsNotEmpty();
			await Assert.That(answers.Where(a => a.Result is not (LogicResult.Same or LogicResult.MadeByCompiler))).IsEmpty().Because(Describe(answers));
		}
	}

	[Test]
	public async Task TheSameSourceIsTheSame()
	{
		string source = CreateSource(Freedoms.Select(f => f.Before));
		using LogicSample sample = new();
		IReadOnlyList<MethodLogic> answers = await sample.Check(source, source);

		await Assert.That(answers.Where(a => a.Result is not LogicResult.Same)).IsEmpty();
	}

	/// <summary>
	/// Nobody knows what a stub does, so two of them are not the same, although both return zero.
	/// </summary>
	[Test]
	public async Task AStubIsNeverTheSameAsAnotherOne()
	{
		const string Before = "public class Unit { public int First() { return 0; } public int Second() { return 0; } public int Run() { return First(); } }";
		using LogicSample sample = new();
		sample.Stubs = ["First", "Second"];
		IReadOnlyList<MethodLogic> answers = await sample.Check(Before, Before.Replace("return First();", "return Second();", StringComparison.Ordinal));

		using (Assert.Multiple())
		{
			await Assert.That(LogicSample.Find(answers, "First").Result).IsEqualTo(LogicResult.EmptyBefore);
			await Assert.That(LogicSample.Find(answers, "Run").Result).IsEqualTo(LogicResult.Different);
		}
	}

	/// <summary>
	/// The class library of the editor has methods that only throw, because the runtime has its own code for them. In place of the call, they would
	/// hide everything that follows.
	/// </summary>
	[Test]
	[Arguments("[Intrinsic] public View(string text) { throw new NotSupportedException(); }")]
	[Arguments("[Intrinsic] public View(string text) { length = -1; throw new InvalidOperationException(); }")]
	[Arguments("public View(string text) { throw new PlatformNotSupportedException(\"not here\"); }")]
	[Arguments("public View(string text) { throw null; }")]
	public async Task AStandInDoesNotHideWhatFollows(string constructor)
	{
		string before = $$"""
			using System;
			using System.Runtime.CompilerServices;
			namespace System.Runtime.CompilerServices { internal sealed class IntrinsicAttribute : Attribute { } }
			public class View { public int length; {{constructor}} }
			public class Unit { public int total; public int Run(string text) { View view = new View(text); return view.length == total ? 1 : 2; } }
			""";
		using LogicSample sample = new();
		IReadOnlyList<MethodLogic> answers = await sample.Check(before, before.Replace("== total", "!= total", StringComparison.Ordinal));

		await Assert.That(LogicSample.Find(answers, "Run").Result).IsEqualTo(LogicResult.Different);
	}

	/// <summary>
	/// The same, but the method first asks if it can work here. The library has only one answer to that.
	/// </summary>
	[Test]
	public async Task AnExceptionOfAStandInIsNoProof()
	{
		const string Before = """
			using System;
			public class View { public int length; static bool Works() { return false; } public View(string text) { if (!Works()) { throw new PlatformNotSupportedException(); } length = text.Length; } }
			public class Unit { public int total; public int Run(string text) { View view = new View(text); return view.length == total ? 1 : 2; } }
			""";
		using LogicSample sample = new();
		IReadOnlyList<MethodLogic> answers = await sample.Check(Before, Before.Replace("== total", "!= total", StringComparison.Ordinal));

		await Assert.That(LogicSample.Find(answers, "Run").Result).IsNotEqualTo(LogicResult.Same).And.IsNotEqualTo(LogicResult.SameWhereCompared);
	}

	/// <summary>
	/// A method of the game that throws such an exception itself is not a stand-in for anything.
	/// </summary>
	[Test]
	public async Task AMethodThatThrowsByItselfIsCompared()
	{
		const string Before = "public class Unit { public int total; public int Run(int a) { int b = total; if (a > b) { throw new System.NotSupportedException(); } return a + b; } }";
		using LogicSample sample = new();
		IReadOnlyList<MethodLogic> answers = await sample.Check(Before, Before.Replace("int b = total; if (a > b)", "if (a > total)", StringComparison.Ordinal).Replace("return a + b", "return total + a", StringComparison.Ordinal));

		await Assert.That(LogicSample.Find(answers, "Run").Result).IsEqualTo(LogicResult.Same);
	}

	[Test]
	public async Task AMissingMethodIsNamed()
	{
		const string Before = "public class Unit { static Unit() { total = 0; } public static int total; public int Run() { return total; } public int Walk() { return 2; } }";
		using LogicSample sample = new();
		IReadOnlyList<MethodLogic> answers = await sample.Check(Before, "public class Unit { public static int total; public int Run() { return total; } }");

		using (Assert.Multiple())
		{
			await Assert.That(LogicSample.Find(answers, "Walk").Result).IsEqualTo(LogicResult.Missing);
			await Assert.That(LogicSample.Find(answers, ".cctor").Result).IsEqualTo(LogicResult.Same).Because("static fields are zero anyway");
		}
	}

	/// <summary>
	/// The code of a lambda expression is a part of the method around it. If that has no code, the decompiler does not show the lambda expression.
	/// </summary>
	[Test]
	[Arguments(false, LogicResult.Missing)]
	[Arguments(true, LogicResult.MadeByCompiler)]
	public async Task ALambdaExpressionBelongsToTheMethodAroundIt(bool isStub, LogicResult expected)
	{
		const string Before = "public class Unit { public System.Func<int, int> Get() { return v => v * 2; } }";
		using LogicSample sample = new();
		sample.Stubs = isStub ? ["Get"] : [];
		IReadOnlyList<MethodLogic> answers = await sample.Check(Before, "public class Unit { public System.Func<int, int> Get() { return null; } }");

		await Assert.That(answers.Single(a => a.Method.Contains(">b__", StringComparison.Ordinal)).Result).IsEqualTo(expected);
	}

	/// <summary>
	/// The decompiler writes the first stores of a constructor where the fields are declared, and a compiler leaves out those of zeros.
	/// </summary>
	[Test]
	[Arguments("public int a = 5; public int b; public Unit() { b = 0; }", "public int a = 5; public int b = 0;", LogicResult.Same)]
	[Arguments("public int a; public Unit() { a = 5; }", "public int a = 5;", LogicResult.Same)]
	[Arguments("public int a; public Unit() { a = 5; }", "public int a = 6;", LogicResult.Different)]
	[Arguments("public int a = 5; public Unit() { a = 0; }", "public int a = 5;", LogicResult.Different)]
	[Arguments("public int a; public Unit() { Set(ref a); a = 0; } static void Set(ref int v) { v = 3; }", "public int a; public Unit() { Set(ref a); } static void Set(ref int v) { v = 3; }", LogicResult.Different)]
	[Arguments("public int a; public Unit() { Set(); a = 0; } void Set() { a = 3; }", "public int a; public Unit() { Set(); } void Set() { a = 3; }", LogicResult.Different)]
	public async Task FieldsGetTheirValuesInTheConstructor(string before, string after, LogicResult expected)
	{
		using LogicSample sample = new();
		string library = "public class Base { public int c; public Base() { c = 1; } }";
		IReadOnlyList<MethodLogic> answers = await sample.Check($"{library} public class Unit : Base {{ {before} }}", $"{library} public class Unit : Base {{ {after} }}");

		await Assert.That(LogicSample.Find(answers, "Unit::.ctor").Result).IsEqualTo(expected);
	}

	/// <summary>
	/// The base constructor can call a method that sees whether a field has its value already.
	/// </summary>
	[Test]
	[Arguments("public int a; public Unit() { a = 5; }", "public int a = 5;")]
	[Arguments("public int a; public Unit() { a = 0; }", "public int a = 0;")]
	public async Task ABaseConstructorCanSeeWhenAFieldGetsItsValue(string before, string after)
	{
		using LogicSample sample = new();
		string library = "public class Base { public Base() { Awake(); } public virtual void Awake() { } }";
		IReadOnlyList<MethodLogic> answers = await sample.Check($"{library} public class Unit : Base {{ {before} }}", $"{library} public class Unit : Base {{ {after} }}");

		MethodLogic answer = LogicSample.Find(answers, "Unit::.ctor");
		using (Assert.Multiple())
		{
			await Assert.That(answer.Result).IsEqualTo(LogicResult.SameWhereCompared);
			await Assert.That(answer.Detail).Contains("base constructor");
		}
	}

	/// <summary>
	/// A zero in a new array only does nothing if nothing else can be there already.
	/// </summary>
	[Test]
	[Arguments("int[] v = new int[9]; v[2] = 0; v[1] = a; return v;", "int[] v = new int[9]; v[1] = a; return v;", LogicResult.Same)]
	[Arguments("System.Range[] v = new System.Range[9]; v[1] = default; v[2] = new System.Range(a, b); return null;", "System.Range[] v = new System.Range[9]; v[2] = new System.Range(a, b); return null;", LogicResult.Same)]
	[Arguments("int[] v = new int[9]; v[1] = a; v[1] = 0; return v;", "int[] v = new int[9]; v[1] = a; return v;", LogicResult.Different)]
	[Arguments("int[] v = new int[9]; v[a] = 5; v[b] = 0; return v;", "int[] v = new int[9]; v[a] = 5; if ((uint)b >= 9u) { v[b] = 1; } return v;", LogicResult.Different)]
	public async Task AZeroInANewArrayIsOnlyLeftOutIfNothingIsThere(string before, string after, LogicResult expected)
	{
		using LogicSample sample = new();
		IReadOnlyList<MethodLogic> answers = await sample.Check($"public class Unit {{ public int[] Run(int a, int b) {{ {before} }} }}", $"public class Unit {{ public int[] Run(int a, int b) {{ {after} }} }}");

		await Assert.That(LogicSample.Find(answers, "Run").Result).IsEqualTo(expected);
	}

	/// <summary>
	/// If the code of an iterator could not be recovered, its class says nothing, and neither does the method that creates it.
	/// </summary>
	[Test]
	public async Task AnIteratorWithoutCodeHadNoneBefore()
	{
		const string Before = "public class Unit { public int health; public System.Collections.IEnumerator Run() { yield return health; } }";
		using LogicSample sample = new();
		sample.Stubs = ["MoveNext"];
		IReadOnlyList<MethodLogic> answers = await sample.Check(Before, "public class Unit { public int health; public System.Collections.IEnumerator Run() { yield break; } }");

		await Assert.That(answers.Where(a => a.Key.Token != 0 && a.Result is not LogicResult.EmptyBefore).Select(a => a.Method)).IsEquivalentTo(["System.Void Unit::.ctor()"]);
	}

	/// <summary>
	/// Every body is the same here, but a call through the base class or the interface ends in another method.
	/// </summary>
	[Test]
	[Arguments("public override int Speed()", "public new virtual int Speed()", "Tank::Speed")]
	[Arguments("int IFast.Boost()", "public int Boost()", "Tank::IFast.Boost")]
	public async Task AVirtualCallThatReachesAnotherMethodIsAChange(string before, string after, string method)
	{
		const string Before = """
			public interface IFast { int Boost(); }
			public class Unit : IFast { public virtual int Speed() { return 1; } public int Boost() { return 1; } }
			public class Tank : Unit, IFast { public override int Speed() { return 2; } int IFast.Boost() { return 3; } }
			""";
		string changed = Before.Replace(before, after, StringComparison.Ordinal);
		if (after.EndsWith("Boost()", StringComparison.Ordinal))
		{
			// The method is still there under another name, and nothing says that it is the one of the interface.
			changed = changed.Replace("class Tank : Unit, IFast", "class Tank : Unit", StringComparison.Ordinal);
		}
		using LogicSample sample = new();
		IReadOnlyList<MethodLogic> answers = await sample.Check(Before, changed);

		await Assert.That(LogicSample.Find(answers, method).Result).IsNotEqualTo(LogicResult.Same);
	}

	[Test]
	public async Task WhatTheRepairHasEmptiedIsNotCompared()
	{
		const string Before = "public class Unit { public int health; public int First() { return health; } public int Run() { return First(); } }";
		using LogicSample sample = new();
		sample.Replaced = ["First"];
		IReadOnlyList<MethodLogic> answers = await sample.Check(Before, Before.Replace("return health;", "return 0;", StringComparison.Ordinal));

		using (Assert.Multiple())
		{
			await Assert.That(answers.Where(a => a.Method.Contains("::First(", StringComparison.Ordinal))).IsEmpty();
			await Assert.That(LogicSample.Find(answers, "Run").Result).IsEqualTo(LogicResult.Same);
		}
	}

	[Test]
	public async Task AnAddedMethodHasNoToken()
	{
		using LogicSample sample = new();
		IReadOnlyList<MethodLogic> answers = await sample.Check("public class Unit { }", "public class Unit { public int Extra() { throw new System.NotImplementedException(); } }");

		await Assert.That(LogicSample.Find(answers, "Extra").Key).IsEqualTo(new MethodKey(LogicSample.Name, 0));
	}

	/// <summary>
	/// Many paths are too much for the small budget. A method in a file that changed gets the large one.
	/// </summary>
	[Test]
	[Arguments(false, LogicResult.SameWhereCompared)]
	[Arguments(true, LogicResult.Same)]
	public async Task AMethodInAChangedFileGetsMoreWork(bool isTouched, LogicResult expected)
	{
		string steps = string.Concat(Enumerable.Range(0, 7).Select(i => $"if (values[{i}] == x) {{ Log(x + {i}); }} "));
		string before = $"public class Unit {{ static void Log(int v) {{ }} public void Run(int x, int[] values) {{ {steps} }} }}";
		using LogicSample sample = new();
		sample.Touched = isTouched ? ["Run"] : [];
		IReadOnlyList<MethodLogic> answers = await sample.Check(before, before.Replace("Log(x + 3)", "Log(3 + x)", StringComparison.Ordinal));

		await Assert.That(LogicSample.Find(answers, "Run").Result).IsEqualTo(expected);
	}

	/// <summary>
	/// The loop asks again after each repair that it takes back.
	/// </summary>
	[Test]
	public async Task ASecondQuestionGetsNewAnswers()
	{
		const string Before = "public class Unit { public int health; public int Run(int a) { return health + a; } public int Walk(int a) { return health - a; } }";
		using LogicSample sample = new();
		LogicResult first = LogicSample.Find(await sample.Check(Before, Before.Replace("health + a", "a + health", StringComparison.Ordinal)), "Run").Result;
		await sample.SetScripts(Before.Replace("health + a", "a * health", StringComparison.Ordinal));
		LogicResult second = LogicSample.Find(sample.CheckAgain(), "Run").Result;
		await sample.SetScripts(Before.Replace("health + a", "a + health", StringComparison.Ordinal));
		LogicResult third = LogicSample.Find(sample.CheckAgain(), "Run").Result;

		await Assert.That(new[] { first, second, third }).IsEquivalentTo([LogicResult.Same, LogicResult.Different, LogicResult.Same]);
	}

	/// <summary>
	/// After a repair, only the assemblies that were compiled again are asked for. The others are still the ones of the scripts.
	/// </summary>
	[Test]
	public async Task TheAssembliesOfEarlierQuestionsStayKnown()
	{
		const string First = "public class Tool { public static int Twice(int v) { return v * 2; } }";
		using LogicSample sample = new();
		await sample.Check(First, First, null, "public class Unit { public int Run(int v) { return Tool.Twice(v); } }");
		IReadOnlyList<MethodLogic> answers = await sample.CheckSecond("public class Unit { public int Run(int v) { return v * 2; } }");

		await Assert.That(LogicSample.Find(answers, "Run").Result).IsEqualTo(LogicResult.Same);
	}

	[Test]
	public async Task ACancelEndsTheWork()
	{
		using LogicSample sample = new();
		await sample.Check("public class Unit { }", "public class Unit { }");
		using ExportControl control = new();
		control.Cancel();

		await Assert.That(() => sample.CheckAgain(control)).Throws<OperationCanceledException>();
	}

	/// <summary>
	/// The decompiler writes characters that C# does not know as numbers.
	/// </summary>
	[Test]
	public async Task NamesThatCSharpCannotSayAreFound()
	{
		using LogicSample sample = new();
		IReadOnlyList<MethodLogic> answers = await sample.Check(
			"public class Unit { public int health; public int Run() { return health; } } public class Tool { }",
			"public class Unit { public int hea_0040lth; public int Run_002ELater() { return hea_0040lth; } } public class Tool_0024 { }", module =>
			{
				TypeDefinition unit = module.TopLevelTypes.Single(t => t.Name == "Unit");
				unit.Fields.Single().Name = "hea@lth";
				unit.Methods.Single(m => m.Name == "Run").Name = "Run.Later";
				module.TopLevelTypes.Single(t => t.Name == "Tool").Name = "Tool$";
			});

		await Assert.That(answers.Where(a => a.Result is not LogicResult.Same)).IsEmpty();
	}

	/// <summary>
	/// Nobody can say what code with pointers does, so all that is left are the names in it.
	/// </summary>
	[Test]
	[Arguments("500 + *p", LogicResult.NotComparable)]
	[Arguments("1 + *p", LogicResult.Different)]
	[Arguments("500 + *p + Second()", LogicResult.Different)]
	public async Task AMethodThatNobodyUnderstandsHasToNameTheSame(string after, LogicResult expected)
	{
		const string Before = "public unsafe class Unit { static int Second() { return 9; } public static int Run(int* p) { int value = *p; return value + 500; } }";
		using LogicSample sample = new();
		IReadOnlyList<MethodLogic> answers = await sample.Check(Before, Before.Replace("int value = *p; return value + 500;", $"return {after};", StringComparison.Ordinal));

		await Assert.That(LogicSample.Find(answers, "Run").Result).IsEqualTo(expected);
	}

	/// <summary>
	/// Nobody proves these, and a state in which they differ is one that never happens: a value in a <see cref="Nullable{T}"/> without one, or
	/// an array that is no collection.
	/// </summary>
	[Test]
	[Arguments("return flag.GetValueOrDefault();", "return flag == true;")]
	[Arguments("return Get().GetValueOrDefault(false);", "return Get().GetValueOrDefault();")]
	[Arguments("object a = numbers; System.Collections.Generic.ICollection<int> c = a as System.Collections.Generic.ICollection<int>; return c != null && c.Contains(5);",
		"return numbers != null && ((System.Collections.Generic.ICollection<int>)numbers).Contains(5);")]
	public async Task AStateThatNeverHappensIsNoDifference(string before, string after)
	{
		using LogicSample sample = new();
		IReadOnlyList<MethodLogic> answers = await sample.Check($"public class Unit {{ public bool? flag; public int[] numbers; bool? Get() {{ return flag; }} public bool Run() {{ {before} }} }}", $"public class Unit {{ public bool? flag; public int[] numbers; bool? Get() {{ return flag; }} public bool Run() {{ {after} }} }}");

		MethodLogic answer = LogicSample.Find(answers, "Run");
		await Assert.That(answer.Result).IsNotEqualTo(LogicResult.Different).Because(answer.Detail ?? "");
	}

	/// <summary>
	/// The source of an event with code of its own needs another name for the field. The decompiler takes this one.
	/// </summary>
	[Test]
	[Arguments("changed.Invoke();", LogicResult.Same)]
	[Arguments("other.Invoke();", LogicResult.Different)]
	public async Task TheFieldOfAnEventCanHaveAnotherName(string code, LogicResult expected)
	{
		const string After = """
			public class Unit
			{
				private System.Action m_changed;
				private System.Action other;
				public event System.Action changed { add { m_changed += value; } remove { m_changed -= value; } }
				public void Run() { CODE }
			}
			""";
		using LogicSample sample = new();
		IReadOnlyList<MethodLogic> answers = await sample.Check("public class Unit { private System.Action other; public event System.Action changed; public void Run() { changed.Invoke(); } }",
			After.Replace("CODE", code.Replace("changed", "m_changed", StringComparison.Ordinal), StringComparison.Ordinal));

		await Assert.That(LogicSample.Find(answers, "Run").Result).IsEqualTo(expected);
	}

	/// <summary>
	/// If only the event has another name, its field is still no place where a compiler keeps the delegate of a lambda expression.
	/// </summary>
	[Test]
	public async Task TheFieldOfARenamedEventIsNotEmpty()
	{
		const string source = "public class Unit { public static event System.Action changed; public static void Run() { if (changed != null) { changed.Invoke(); } } }";
		using LogicSample sample = new();
		IReadOnlyList<MethodLogic> answers = await sample.Check(source, source.Replace("if (changed != null) { changed.Invoke(); }", "System.Action a = changed; if (a != null) { a.Invoke(); }"), module => module.TopLevelTypes.Single(t => t.Name == "Unit").Events.Single().Name = "x");

		MethodLogic answer = LogicSample.Find(answers, "Run");
		await Assert.That(answer.Result).IsNotEqualTo(LogicResult.Different).Because(answer.Detail ?? "");
	}

	/// <summary>
	/// The linker can remove the property of an indexer and leave its methods. The source then needs an indexer for the interface.
	/// </summary>
	[Test]
	[Arguments("return key + 1;", LogicResult.Same)]
	[Arguments("return key + 2;", LogicResult.Different)]
	[Arguments("throw new System.NotImplementedException();", LogicResult.Different)]
	public async Task TheMethodOfAnIndexerIsFoundInTheInterface(string code, LogicResult expected)
	{
		const string Library = "public interface IShelf { int this[int key] { get; } }";
		using LogicSample sample = new();
		IReadOnlyList<MethodLogic> answers = await sample.Check($"{Library} public class Unit : IShelf {{ public int this[int key] {{ get {{ return key + 1; }} }} }}",
			$"{Library} public class Unit : IShelf {{ int IShelf.this[int key] {{ get {{ {code} }} }} }}", module => module.TopLevelTypes.Single(t => t.Name == "Unit").Properties.Clear());

		await Assert.That(LogicSample.Find(answers, "Unit::get_Item").Result).IsEqualTo(expected);
	}

	/// <summary>
	/// A lambda expression whose name an obfuscator has changed, and whose code nobody could recover. The compiler puts it somewhere else,
	/// because it does not use the object any more.
	/// </summary>
	[Test]
	[Arguments("Use(x => { });", LogicResult.NotComparable)]
	[Arguments("Use(null);", LogicResult.Different)]
	public async Task ALambdaExpressionWithoutCodeIsNotMissing(string code, LogicResult expected)
	{
		const string Source = """
			public class Unit
			{
				public int health;
				private static void Use(System.Action<int> action) { action(5); }
				[System.Runtime.CompilerServices.CompilerGenerated] private void Qx(int x) { }
				public void Run() { health = 1; CODE }
			}
			""";
		using LogicSample sample = new();
		sample.Stubs = ["Qx"];
		IReadOnlyList<MethodLogic> answers = await sample.Check(Source.Replace("CODE", "Use(Qx);", StringComparison.Ordinal), Source.Replace("CODE", code, StringComparison.Ordinal));

		await Assert.That(LogicSample.Find(answers, "Run").Result).IsEqualTo(expected);
	}

	/// <summary>
	/// The decompiler writes such a method where it is used and once more as a method, and inside of the first one it has the name of the second.
	/// </summary>
	[Test]
	[Arguments("health++; Use(Qx);", LogicResult.Same)]
	[Arguments("health--; Use(Qx);", LogicResult.Different)]
	public async Task ALambdaExpressionCanUseItself(string code, LogicResult expected)
	{
		const string Source = """
			public class Unit
			{
				public int health;
				private static void Use(System.Action action) { action(); }
				[System.Runtime.CompilerServices.CompilerGenerated] private void Qx() { health++; Use(Qx); }
				public void Run() { CODE }
			}
			""";
		using LogicSample sample = new();
		IReadOnlyList<MethodLogic> answers = await sample.Check(Source.Replace("CODE", "Use(Qx);", StringComparison.Ordinal), Source.Replace("CODE", $"Use(() => {{ {code} }});", StringComparison.Ordinal));

		await Assert.That(LogicSample.Find(answers.Where(a => a.Key.Token != 0), "Qx").Result).IsEqualTo(expected);
	}
	/// <summary>
	/// C# only allows the access to a protected field of the own type, so the decompiler casts the object before the store and not behind it.
	/// </summary>
	[Test]
	[Arguments("((Unit)target).stage = 1; ((Unit)target).Fire(); ((Unit)target).stage = 0;", false)]
	[Arguments("((Unit)target).stage = 1; ((Unit)target).Fire(); ((Unit)target).stage = 2;", true)]
	[Arguments("((Unit)target).Fire(); ((Unit)target).stage = 0;", true)]
	public async Task AnObjectOfAWrongTypeCanBeNoticedEarlier(string code, bool isDifferent)
	{
		const string source = """
			public class Base { public int stage; }
			public class Unit : Base { public static int log; public void Fire() { log += stage; } public static void Handle(Base target) { CODE } }
			""";
		using LogicSample sample = new();

		IReadOnlyList<MethodLogic> answers = await sample.Check(source.Replace("CODE", "target.stage = 1; ((Unit)target).Fire(); target.stage = 0;"), source.Replace("CODE", code));

		MethodLogic answer = LogicSample.Find(answers, "Handle");
		await Assert.That(answer.Result is LogicResult.Different).IsEqualTo(isDifferent).Because(answer.Detail ?? "");
	}

	/// <summary>
	/// The serializers of protobuf-net are written by a tool that forgets to say that its methods are overrides. The source has to say it.
	/// </summary>
	[Test]
	public async Task AnAbstractMethodThatNobodyReplacedCanGetItsOverride()
	{
		const string source = "public abstract class Model { public abstract int GetKey(int id); public int Use(int id) { return GetKey(id) + 1; } } public class Door : Model { public override int GetKey(int id) { return id * 3; } }";
		using LogicSample sample = new();

		IReadOnlyList<MethodLogic> answers = await sample.Check(source, source, module => module.GetAllTypes().Single(t => t.Name == "Door").Methods.Single(m => m.Name == "GetKey").IsNewSlot = true);

		await Assert.That(answers.Where(answer => answer.Result is not LogicResult.Same).Select(answer => $"{answer.Method}: {answer.Detail}")).IsEmpty();
	}

	/// <summary>
	/// The native compiler can copy the code behind a branch. Then the game has a lambda expression once and uses it twice, and the source has it twice.
	/// </summary>
	[Test]
	[Arguments("more", LogicResult.Same)]
	[Arguments("more + 1", LogicResult.Different)]
	public async Task ALambdaExpressionThatIsUsedTwiceCanBeWrittenTwice(string second, LogicResult expected)
	{
		const string source = """
			public static class Door
			{
				private static int Use(System.Func<int> f) { return f(); }
				public static int Open(bool isFirst, int more) { if (isFirst) { return Use(() => more) + 5; } return Use(() => SECOND) - 7; }
			}
			""";
		using LogicSample sample = new();

		IReadOnlyList<MethodLogic> answers = await sample.Check(source.Replace("SECOND", "more"), source.Replace("SECOND", second), module =>
		{
			CilInstruction[] lambdas = [.. module.GetAllTypes().SelectMany(t => t.Methods).Single(m => m.Name == "Open").CilMethodBody!.Instructions.Where(i => i.OpCode.Code is CilCode.Ldftn)];
			lambdas[1].Operand = lambdas[0].Operand;
		});

		await Assert.That(LogicSample.Find(answers, "Open").Result).IsEqualTo(expected).Because(LogicSample.Find(answers, "Open").Detail ?? "");
	}


	/// <summary>
	/// A compiler can name the method itself if the class is sealed.
	/// </summary>
	[Test]
	public async Task AnInterfaceOfASealedClassIsKnown()
	{
		const string Source = "public sealed class Unit : System.IDisposable { public static int count; void System.IDisposable.Dispose() { count++; } public void Run() { ((System.IDisposable)this).Dispose(); } }";
		using LogicSample sample = new();
		IReadOnlyList<MethodLogic> answers = await sample.Check(Source, Source, module =>
		{
			TypeDefinition type = module.TopLevelTypes.Single(t => t.Name == "Unit");
			type.Methods.Single(m => m.Name == "Run").CilMethodBody!.Instructions.Single(i => i.OpCode.Code is CilCode.Callvirt).ReplaceWith(CilOpCodes.Call, type.Methods.Single(m => m.Name == "System.IDisposable.Dispose"));
		});

		await Assert.That(LogicSample.Find(answers, "Run").Result).IsEqualTo(LogicResult.Same);
	}

	/// <summary>
	/// The native compiler does not compute everything that it could, but the C# compiler does.
	/// </summary>
	[Test]
	[Arguments("*p * 2f", LogicResult.NotComparable)]
	[Arguments("*p * 2f * 300f", LogicResult.Different)]
	[Arguments("*p", LogicResult.Different)]
	public async Task AComputedNumberIsNotLost(string after, LogicResult expected)
	{
		const string Before = "public unsafe class Unit { public static float Run(float* p) { return *p * 300f; } }";
		using LogicSample sample = new();
		IReadOnlyList<MethodLogic> answers = await sample.Check(Before, Before.Replace("*p * 300f", after, StringComparison.Ordinal), module =>
		{
			CilInstructionCollection code = module.GetAllTypes().SelectMany(t => t.Methods).Single(m => m.Name == "Run").CilMethodBody!.Instructions;
			int number = code.ToList().FindIndex(i => i.OpCode.Code is CilCode.Ldc_R4);
			code.InsertRange(number + 1, [new CilInstruction(CilOpCodes.Ldc_I4, 150), new CilInstruction(CilOpCodes.Conv_R4), new CilInstruction(CilOpCodes.Div)]);
		});

		await Assert.That(LogicSample.Find(answers, "Run").Result).IsEqualTo(expected);
	}

	/// <summary>
	/// The decompiler can write the conversion of a condition as a choice between two numbers.
	/// </summary>
	[Test]
	[Arguments("*p > 5f ? 1f : 0f", LogicResult.NotComparable)]
	[Arguments("*p > 6f ? 1f : 0f", LogicResult.Different)]
	[Arguments("*p > 5f ? 3f : 0f", LogicResult.Different)]
	public async Task AChoiceBetweenOneAndZeroIsNoNewNumber(string after, LogicResult expected)
	{
		const string Before = "public unsafe class Unit { public static float Run(float* p) { return (float)(*p > 5f ? 1 : 0); } }";
		using LogicSample sample = new();
		IReadOnlyList<MethodLogic> answers = await sample.Check(Before, Before.Replace("(float)(*p > 5f ? 1 : 0)", after, StringComparison.Ordinal));

		await Assert.That(LogicSample.Find(answers, "Run").Result).IsEqualTo(expected);
	}

	private static async Task<IReadOnlyList<MethodLogic>> Check((string Name, string Before, string After)[] methods)
	{
		using LogicSample sample = new();
		// The other order of the methods gives everything that the compiler makes other numbers.
		return await sample.Check(CreateSource(methods.Select(m => m.Before)), CreateSource(methods.Select(m => m.After).Reverse()));
	}

	private static string CreateSource(IEnumerable<string> methods)
	{
		return $"public class Unit\n{{\n{Members}\n{string.Join('\n', methods.Select(m => $"public {m}"))}\n}}\npublic class Special : Unit {{ public new int Size() {{ return 20; }} }}";
	}

	private static string Describe(IEnumerable<MethodLogic> answers)
	{
		return string.Join("; ", answers.Select(a => $"{a.Method} is {a.Result} ({a.Detail})"));
	}
}
