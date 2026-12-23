using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emit;

/// <summary>
/// Methods with lambda expressions, for which the compiler has made methods and classes that no source code can name.
/// </summary>
internal class LambdaTests
{
	private const MethodAttributes Constructor = MethodAttributes.Public;
	private const string ClosureName = "<>c__DisplayClass4_0";

	private readonly EmissionFixture fixture = new();
	private readonly TypeDefinition callback;
	private readonly ManagedMethod createCallback;

	/// <summary>
	/// <c>public delegate void Callback();</c>
	/// </summary>
	public LambdaTests()
	{
		TypeDefinition multicast = new("System", "MulticastDelegate", TypeAttributes.Public, Game.Model.ObjectType.Definition);
		Game.Model.ObjectType.Definition!.DeclaringModule!.TopLevelTypes.Add(multicast);
		// The decompiler looks for the mark of the compiler, and for that it has to know the type of the attribute.
		TypeDefinition mark = new("System.Runtime.CompilerServices", "CompilerGeneratedAttribute", TypeAttributes.Public, Game.Model.ObjectType.Definition);
		mark.Methods.Add(new MethodDefinition(".ctor", MethodAttributes.Public | MethodAttributes.SpecialName | MethodAttributes.RuntimeSpecialName, MethodSignature.CreateInstance(Game.Scripts.CorLibTypeFactory.Void)));
		Game.Model.ObjectType.Definition!.DeclaringModule!.TopLevelTypes.Add(mark);
		callback = fixture.AddType("Callback", multicast, TypeAttributes.Public | TypeAttributes.Sealed);
		createCallback = fixture.AddMethod(callback, ".ctor", MethodAttributes.Public, null, Game.Model.ObjectType, Game.Model.GetManagedType(Game.Scripts.CorLibTypeFactory.IntPtr));
		createCallback.Definition.ImplAttributes = MethodImplAttributes.Runtime;
		fixture.AddMethod(callback, "Invoke", MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.NewSlot, null).Definition.ImplAttributes = MethodImplAttributes.Runtime;
	}

	private SampleGame Game => fixture.Game;

	/// <summary>
	/// <c>private void Run() { return () => { health = 3; }; }</c>
	/// </summary>
	[Test]
	public async Task ADelegateOfALambdaExpressionIsTheExpression()
	{
		ManagedMethod run = fixture.AddMethod("Run", Game.Model.GetManagedType(callback));
		ManagedMethod lambda = AddLambda(Game.Unit.Definition!, "<Run>b__4_0");
		SetBody(lambda, (t, r) => SetHealth(t, r, t.Argument(0, Game.Unit), t.Constant(3, 32)));
		string source = fixture.Print(run, (t, r) => Create(t, r, t.Argument(0, Game.Unit), lambda));

		await Assert.That(source).IsEqualTo("return () =>\n{\nhealth = 3;\n};");
	}

	[Test]
	public async Task ALambdaExpressionOfAnotherMethodHasNoName()
	{
		ManagedMethod run = fixture.AddMethod("Run", Game.Model.GetManagedType(callback));
		ManagedMethod other = AddLambda(Game.Unit.Definition!, "<RunOther>b__4_0");
		ManagedMethod own = AddLambda(Game.Unit.Definition!, "<Run>b__4_1");

		using (Assert.Multiple())
		{
			await Assert.That(fixture.FindReason(run, (t, r) => Create(t, r, t.Argument(0, Game.Unit), other))).IsEqualTo(StubReason.CompilerGeneratedMember);
			await Assert.That(fixture.FindReason(fixture.AddMethod("Walk", null), (t, r) => r.Call(0, own, [t.Argument(0, Game.Unit)]))).IsEqualTo(StubReason.CompilerGeneratedMember).Because("it is only called through its delegate");
		}
	}

	/// <summary>
	/// <c>private Callback Run(int amount) { return () => { health = amount; }; }</c>. The decompiler also looks at the constructor of the
	/// class for the variables, so that one is rebuilt without its machine code.
	/// </summary>
	[Test]
	public async Task AVariableOfALambdaExpressionIsAVariable()
	{
		(ManagedType closure, ManagedField self, ManagedField amount, ManagedMethod constructor, ManagedMethod lambda) = AddClosure();
		CompilerGeneratedBodies.TryRebuild(constructor.Definition, out string? pattern);
		SetBody(lambda, (t, r) =>
		{
			Term unit = r.Load(t.FieldAddress(t.Argument(0, closure), self), Game.Unit);
			Term value = r.Load(t.FieldAddress(t.Argument(0, closure), amount), Game.Int32);
			r.CheckNotNull(0, unit);
			return SetHealth(t, r, unit, value);
		});
		string source = fixture.Print(fixture.AddMethod("Run", Game.Model.GetManagedType(callback), Game.Int32), (t, r) =>
		{
			Term created = r.Allocate(0, closure);
			r.Call(0, constructor, [created]);
			r.Store(0, t.FieldAddress(created, self), Game.Unit, t.Argument(0, Game.Unit));
			r.Store(0, t.FieldAddress(created, amount), Game.Int32, t.Argument(1, Game.Int32));
			return Create(t, r, created, lambda);
		});

		using (Assert.Multiple())
		{
			await Assert.That(pattern).IsEqualTo("closure constructor");
			await Assert.That(source).IsEqualTo("return () =>\n{\nhealth = P_0;\n};");
		}
	}

	/// <summary>
	/// The decompiler only finds the variables again if the object is used like the compiler does it.
	/// </summary>
	[Test]
	public async Task OtherUsesOfTheVariablesAreRefused()
	{
		(ManagedType closure, _, ManagedField amount, ManagedMethod constructor, ManagedMethod lambda) = AddClosure();
		ManagedMethod show = fixture.AddMethod("Show", null, Game.Model.ObjectType);
		CilInstruction create = new(CilOpCodes.Newobj, constructor.Definition);
		CilInstruction[] start = [create, new(CilOpCodes.Stloc_0)];
		CilInstruction[] set = [new(CilOpCodes.Ldloc_0), new(CilOpCodes.Ldarg_1), new(CilOpCodes.Stfld, amount.Definition)];
		CilInstruction[] use = [new(CilOpCodes.Ldloc_0), new(CilOpCodes.Ldftn, lambda.Definition), new(CilOpCodes.Newobj, createCallback.Definition)];
		CilInstruction end = new(CilOpCodes.Ret);
		ManagedField cache = fixture.AddField(closure.Definition!, "<>9__1", Game.Model.GetManagedType(callback));

		using (Assert.Multiple())
		{
			await Assert.That(FindProblem([new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldfld, cache.Definition), end])).IsNotNull().Because("an expression inside of another one is kept there, and the decompiler mixes up two of them");
			await Assert.That(FindProblem([new(CilOpCodes.Ldarg_0), .. use[1..], new(CilOpCodes.Stfld, cache.Definition), end])).IsNotNull();
			await Assert.That(FindProblem([.. start, .. set, .. use, end])).IsNull();
			await Assert.That(FindProblem([.. start, .. set, new(CilOpCodes.Ldloc_0), new(CilOpCodes.Ldfld, amount.Definition), end])).IsNull();
			await Assert.That(FindProblem([create, .. use[1..], end])).IsNotNull().Because("it is in no local");
			await Assert.That(FindProblem([.. start, new(CilOpCodes.Ldloc_0), end])).IsNotNull().Because("it is returned");
			await Assert.That(FindProblem([.. start, .. start, .. use, end])).IsNotNull().Because("the local gets another object");
			await Assert.That(FindProblem([.. start, new(CilOpCodes.Ldnull), new(CilOpCodes.Stloc_0), .. use, end])).IsNotNull().Because("the local gets another value");
			await Assert.That(FindProblem([.. start, new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldloc_0), new(CilOpCodes.Call, show.Definition), .. use, end])).IsNotNull().Because("another method gets it");
			await Assert.That(FindProblem([.. start, new(CilOpCodes.Ldloc_0), new(CilOpCodes.Callvirt, lambda.Definition), .. use, end])).IsNotNull().Because("the expression is called directly");
			await Assert.That(FindProblem([.. start, new(CilOpCodes.Ldloc_0), new(CilOpCodes.Ldnull), new(CilOpCodes.Ceq), new(CilOpCodes.Pop), .. use, end])).IsNotNull().Because("it is compared");
			await Assert.That(FindProblem([.. start, new(CilOpCodes.Ldloca_S, (byte)0), new(CilOpCodes.Pop), .. use, end])).IsNotNull().Because("its address is used");
			await Assert.That(FindProblem([.. start, new(CilOpCodes.Ldloc_0), new(CilOpCodes.Stloc_1), .. use, end])).IsNotNull().Because("it is in two locals");
		}

		string? FindProblem(CilInstruction[] code)
		{
			CilMethodBody body = new();
			body.LocalVariables.Add(new CilLocalVariable(closure.Signature));
			body.LocalVariables.Add(new CilLocalVariable(closure.Signature));
			body.Instructions.AddRange(code.Select(i => new CilInstruction(i.OpCode, i.OpCode.Code is CilCode.Ldloca_S ? body.LocalVariables[0] : i.Operand)));
			return ClosureRules.FindProblem(body);
		}
	}

	/// <summary>
	/// Adds the class that a compiler makes for a lambda expression in <c>Unit.Run</c> that uses <c>this</c> and a parameter.
	/// </summary>
	private (ManagedType Closure, ManagedField Self, ManagedField Amount, ManagedMethod Constructor, ManagedMethod Lambda) AddClosure()
	{
		TypeDefinition definition = fixture.AddType(ClosureName, Game.Scripts.CorLibTypeFactory.Object.Type, TypeAttributes.NestedPrivate | TypeAttributes.Sealed, Game.Unit.Definition);
		fixture.MarkAsGenerated(definition);
		ManagedField self = fixture.AddField(definition, "<>4__this", Game.Unit);
		ManagedField amount = fixture.AddField(definition, "amount", Game.Int32);
		ManagedMethod constructor = fixture.AddMethod(definition, ".ctor", Constructor, null);
		constructor.Definition.CilMethodBody = new CilMethodBody();
		return (Game.Model.GetManagedType(definition), self, amount, constructor, AddLambda(definition, "<Run>b__0"));
	}

	private void SetBody(ManagedMethod method, Func<TermFactory, EffectRecorder, Term?> lift)
	{
		new GeneratedBodyImporter().Attach(method.Definition, fixture.Generate(EmissionFixture.Lift(method, lift)));
	}

	private ManagedMethod AddLambda(TypeDefinition type, string name)
	{
		ManagedMethod lambda = fixture.AddMethod(type, name, type == Game.Unit.Definition ? MethodAttributes.Private : MethodAttributes.Assembly, null);
		fixture.MarkAsGenerated(lambda.Definition);
		return lambda;
	}

	private Term Create(TermFactory terms, EffectRecorder recorder, Term target, ManagedMethod lambda)
	{
		Term result = recorder.Allocate(0, Game.Model.GetManagedType(callback));
		recorder.Call(0, createCallback, [result, target, terms.MethodHandle(lambda)]);
		return result;
	}

	private Term? SetHealth(TermFactory terms, EffectRecorder recorder, Term unit, Term value)
	{
		recorder.Store(0, terms.FieldAddress(unit, Game.FindField("Unit", "health")), Game.Int32, value);
		return null;
	}
}
