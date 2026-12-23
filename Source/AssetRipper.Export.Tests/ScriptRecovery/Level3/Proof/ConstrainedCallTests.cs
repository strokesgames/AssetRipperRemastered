using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Proof;

/// <summary>
/// Tests for calls on a value whose type only inherits the method. The runtime makes such a call on a box with the value.
/// </summary>
internal class ConstrainedCallTests
{
	private readonly SampleGame game = new();
	private readonly ManagedType mode;
	private readonly ManagedMethod ofObject;
	private readonly ManagedMethod ofEnum;

	public ConstrainedCallTests()
	{
		mode = game.FindType("Mode");
		(ofObject, ofEnum) = game.AddTextMethods();
	}

	/// <summary>
	/// <c>return mode.ToString();</c>, as C# compilers write it.
	/// </summary>
	[Test]
	public async Task AnInheritedMethodIsCalledOnABox()
	{
		await Assert.That(FindReason([Address(0), Constrained(mode), Call(CilOpCodes.Callvirt, ofObject), new(CilOpCodes.Ret)])).IsNull();
	}

	[Test]
	public async Task MistakesAreRefused()
	{
		using (Assert.Multiple())
		{
			await Assert.That(FindReason([Address(1), Constrained(mode), Call(CilOpCodes.Callvirt, ofObject), new(CilOpCodes.Ret)])).IsNotNull().Because("it is the other value");
			await Assert.That(FindReason([Address(0), Constrained(game.Byte), Call(CilOpCodes.Callvirt, ofObject), new(CilOpCodes.Ret)])).IsNotNull().Because("a byte is written as a number");
			await Assert.That(FindReason([Address(0), Constrained(game.Point), Call(CilOpCodes.Callvirt, ofObject), new(CilOpCodes.Ret)])).IsNotNull().Because("the address leads to no point");
			await Assert.That(FindReason([Address(0), Call(CilOpCodes.Callvirt, ofObject), new(CilOpCodes.Ret)])).IsNotNull().Because("an address is no object");
			await Assert.That(FindReason([Address(0), Constrained(mode), Call(CilOpCodes.Call, ofObject), new(CilOpCodes.Ret)])).IsNotNull().Because("the prefix belongs to callvirt");
			await Assert.That(FindReason([new(CilOpCodes.Ldarg_0), new(CilOpCodes.Box, mode.Definition), Call(CilOpCodes.Call, ofObject), new(CilOpCodes.Ret)])).IsNotNull().Because("that is the method of object, not the one of enums");
			await Assert.That(FindReason([Address(0), Constrained(mode), Call(CilOpCodes.Callvirt, ofObject), new(CilOpCodes.Pop), new(CilOpCodes.Ldnull), new(CilOpCodes.Ret)])).IsNotNull().Because("the text is lost");
		}
	}

	/// <summary>
	/// A type can implement a method under another name, and then the call does not reach the inherited one.
	/// </summary>
	[Test]
	public async Task AnImplementationWithAnotherNameIsNotOverlooked()
	{
		MethodDefinition other = new("Text", MethodAttributes.Private | MethodAttributes.Virtual, MethodSignature.CreateInstance(game.Model.StringType.Signature));
		mode.Definition!.Methods.Add(other);
		mode.Definition.MethodImplementations.Add(new MethodImplementation(ofObject.Definition, other));

		await Assert.That(FindReason([Address(0), Constrained(mode), Call(CilOpCodes.Callvirt, ofObject), new(CilOpCodes.Ret)])).IsNotNull();
	}

	/// <summary>
	/// An overload with other parameters says nothing certain about the inherited method either.
	/// </summary>
	[Test]
	public async Task AVirtualMethodWithTheSameNameKeepsTheCallUnknown()
	{
		mode.Definition!.Methods.Add(new MethodDefinition("ToString", MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.NewSlot,
			MethodSignature.CreateInstance(game.Model.StringType.Signature, [game.Int32.Signature])));

		await Assert.That(FindReason([Address(0), Constrained(mode), Call(CilOpCodes.Callvirt, ofObject), new(CilOpCodes.Ret)])).IsNotNull();
	}

	/// <summary>
	/// Compares the code with <c>static string Name(Mode a, Mode b) { return a.ToString(); }</c>.
	/// </summary>
	private string? FindReason(ImmutableArray<CilInstruction> code)
	{
		SampleRules rules = new(game);
		BodyChecker checker = new(game.Model, new SampleTypeLayout(game.Model), rules, rules);
		ProofSample sample = ProofSamples.OneBlock(new ProofSamples(game).AddMethod("Name", game.Model.StringType, mode, mode),
			(t, r) => r.Call(0, ofEnum, [r.Box(0, mode, t.Argument(0, mode), game.Model.ObjectType)]), code);
		TermFactory terms = new(EngineLimits.Default);
		CheckResult result = checker.Check(sample.Lift(terms), sample.Generate(terms));
		return result.IsAccepted ? null : $"{result.Obligation}: {result.Detail}";
	}

	private static CilInstruction Address(ushort argument)
	{
		return new CilInstruction(CilOpCodes.Ldarga, argument);
	}

	private static CilInstruction Constrained(ManagedType type)
	{
		return new CilInstruction(CilOpCodes.Constrained, type.Definition);
	}

	private static CilInstruction Call(CilOpCode code, ManagedMethod method)
	{
		return new CilInstruction(code, method.Definition);
	}
}
