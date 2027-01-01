using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Comparison;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Logic;

/// <summary>
/// Gives the answer for one method after the other. Every thread needs its own.
/// </summary>
/// <param name="before">The assemblies of the game.</param>
/// <param name="after">The compiled scripts.</param>
/// <param name="pairs">The members that have other names in the compiled scripts.</param>
/// <param name="use">Knows which lambda expressions the game uses.</param>
/// <param name="answers">The answers from earlier.</param>
internal sealed class MethodComparison(ManagedFolder before, CompiledWorld after, MemberPairs pairs, GeneratedUse use, KnownAnswers answers)
{
	private readonly BuildComparison bodies = new(before.Model, after.Assemblies, pairs, after.HasKnownCode, true);

	/// <summary>
	/// Compares a method with its counterpart.
	/// </summary>
	public MethodLogic Compare(CheckedMethod method)
	{
		try
		{
			LogicResult result = Compare(method, out string? detail);
			return new MethodLogic(method.Key, method.Method.FullName, result, detail);
		}
		catch (Exception exception) when (exception is not OperationCanceledException)
		{
			return new MethodLogic(method.Key, method.Method.FullName, LogicResult.NotComparable, $"{exception.GetType().Name}: {exception.Message}");
		}
	}

	private LogicResult Compare(CheckedMethod method, out string? detail)
	{
		detail = null;
		if (method.IsStub)
		{
			return LogicResult.EmptyBefore;
		}
		if (IsMadeForEveryAssembly(method.Method.DeclaringType!))
		{
			detail = "every compiler makes its own version of this type";
			return LogicResult.MadeByCompiler;
		}
		if (method.Counterpart?.CilMethodBody is not { } body)
		{
			return ExplainMissing(method.Method, out detail);
		}
		if (answers.Find(method, body) is { } known)
		{
			detail = known.Detail;
			return known.Result;
		}
		BodyComparison comparison = bodies.Compare(method.Method, body, ComparisonBudget.Small, out detail);
		if (comparison is BodyComparison.Identical)
		{
			return LogicResult.Same;
		}
		HashSet<MethodDefinition> used = [.. bodies.UsedCode];
		if (method.IsTouched && comparison is not BodyComparison.Equivalent)
		{
			comparison = bodies.Compare(method.Method, body, ComparisonBudget.Full, out detail);
			used.UnionWith(bodies.UsedCode);
		}
		LogicResult result = Judge(method, comparison, ref detail);
		answers.Add(method, body, result, detail, used);
		return result;
	}

	private LogicResult Judge(CheckedMethod method, BodyComparison comparison, ref string? detail)
	{
		switch (comparison)
		{
			case BodyComparison.Identical or BodyComparison.Equivalent:
				return LogicResult.Same;
			case BodyComparison.EquivalentOnSomePaths:
				return LogicResult.SameWhereCompared;
			case BodyComparison.Different:
				return BodyComparer.IsSameWithOtherNames(comparison, detail) ? LogicResult.Same : LogicResult.Different;
			default:
				if (MemberUse.FindDifference(bodies.Members, before.Model, method.Method, after.Assemblies.Model, method.Counterpart!) is not { } difference)
				{
					return LogicResult.NotComparable;
				}
				detail = $"{difference} ({detail})";
				return LogicResult.Different;
		}
	}

	/// <summary>
	/// Says why the compiled scripts do not have a method.
	/// </summary>
	private LogicResult ExplainMissing(MethodDefinition method, out string? detail)
	{
		if (method.IsConstructor && method.IsStatic && StoresOnlyZeros(method.CilMethodBody!))
		{
			detail = "a compiler leaves out a static constructor that only stores zeros";
			return LogicResult.Same;
		}
		if (method.Name!.Value.StartsWith('<') || SourceNames.GetGeneratedType(method.DeclaringType) is not null)
		{
			if (!GeneratedUse.HasSourceCode(method) || use.FindUser(method) is not { } user)
			{
				detail = "nothing in the source uses it";
				return LogicResult.MadeByCompiler;
			}
			if (bodies.FindMethod(user) is { } counterpart && MemberUse.FindDifference(bodies.Members, before.Model, user, after.Assemblies.Model, counterpart) is null)
			{
				detail = $"it is a part of {user.FullName}, and the new compiler has put the code somewhere else";
				return LogicResult.NotComparable;
			}
			detail = $"the code of a lambda expression or an iterator in {user.FullName} is not in the compiled scripts";
			return LogicResult.Missing;
		}
		detail = null;
		return LogicResult.Missing;
	}

	private static bool StoresOnlyZeros(CilMethodBody body)
	{
		return body.Instructions.All(i => i.OpCode.Code is CilCode.Nop or CilCode.Ret or CilCode.Ldnull or CilCode.Stsfld or CilCode.Ldsflda or CilCode.Initobj or CilCode.Conv_I or CilCode.Conv_U or CilCode.Conv_I8
			|| (i.IsLdcI4() && i.GetLdcI4Constant() == 0)
			|| i is { OpCode.Code: CilCode.Ldc_I8, Operand: 0L }
			|| (i.Operand is float single && BitConverter.SingleToInt32Bits(single) == 0)
			|| (i.Operand is double number && BitConverter.DoubleToInt64Bits(number) == 0));
	}

	/// <summary>
	/// Whether a type is one that a compiler puts into every assembly that needs it, or that Unity makes again for each project.
	/// </summary>
	private static bool IsMadeForEveryAssembly(TypeDefinition type)
	{
		return type.CustomAttributes.Any(a => a.Constructor?.DeclaringType?.Name == "EmbeddedAttribute")
			|| type is { Namespace.Value: "Microsoft.CodeAnalysis", Name.Value: "EmbeddedAttribute" }
			|| type.Name?.Value.StartsWith("UnitySourceGenerated", StringComparison.Ordinal) is true
			|| (type.DeclaringType is { } outer && IsMadeForEveryAssembly(outer));
	}
}
