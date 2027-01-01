using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Comparison;

/// <summary>
/// Recognizes methods of a class library whose body is not what the method does, because the runtime has its own code for it.
/// </summary>
/// <remarks>
/// In the class library of the editor, the constructor of <c>System.ByReference</c>, which every <see cref="Span{T}"/> needs, only throws an
/// exception. If such a body took the place of a call, everything behind the first span would look like code that never runs, and two methods
/// that do different things there would look the same.
/// </remarks>
internal static class StandInBodies
{
	/// <summary>
	/// The exceptions that say that nobody should have come there.
	/// </summary>
	private static readonly string[] Exceptions = [nameof(NotSupportedException), nameof(PlatformNotSupportedException), nameof(NotImplementedException)];

	/// <summary>
	/// Whether the body of a method says nothing about what the method does.
	/// </summary>
	/// <param name="method">The method.</param>
	/// <param name="isRecompiled">
	/// Whether both sides call the same methods, because one was compiled from the source of the other. Then nothing is lost if a call stays a call.
	/// A native compiler can put the code of a small method into its caller, so there only a method that is certainly a stand-in counts.
	/// </param>
	public static bool IsStandIn(MethodDefinition method, bool isRecompiled)
	{
		bool isIntrinsic = method.CustomAttributes.Any(a => a.Constructor?.DeclaringType is { Namespace.Value: "System.Runtime.CompilerServices", Name.Value: "IntrinsicAttribute" });
		return isRecompiled ? isIntrinsic || OnlyThrows(method) : isIntrinsic && OnlyThrows(method);
	}

	/// <summary>
	/// Whether an exception is one of those that a stand-in throws.
	/// </summary>
	public static bool IsStandInException(string? @namespace, string? name)
	{
		return @namespace is nameof(System) && Exceptions.Contains(name, StringComparer.Ordinal);
	}

	/// <summary>
	/// Whether a body names one of these exceptions itself.
	/// </summary>
	public static bool CreatesStandInException(CilMethodBody body)
	{
		return body.Instructions.Any(IsCreation);
	}

	/// <summary>
	/// Whether a method does nothing but throw one of these exceptions, or null like the methods of a reference assembly.
	/// </summary>
	private static bool OnlyThrows(MethodDefinition method)
	{
		if (method.CilMethodBody is not { ExceptionHandlers.Count: 0 } body)
		{
			return false;
		}
		CilInstruction[] instructions = [.. body.Instructions.Where(i => i.OpCode.Code is not CilCode.Nop)];
		return instructions is [.., { } last, { OpCode.Code: CilCode.Throw }]
			&& (IsCreation(last) || last.OpCode.Code is CilCode.Ldnull)
			&& Array.TrueForAll(instructions, i => i.OpCode.FlowControl is CilFlowControl.Next or CilFlowControl.Call or CilFlowControl.Throw);
	}

	private static bool IsCreation(CilInstruction instruction)
	{
		return instruction is { OpCode.Code: CilCode.Newobj, Operand: IMethodDescriptor { DeclaringType: { } type } } && IsStandInException(type.Namespace, type.Name);
	}
}
