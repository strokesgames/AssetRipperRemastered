using AsmResolver.PE.DotNet.Cil;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emulation;

/// <summary>
/// Makes a mistake in IL code: another number, condition, field or variable, or a store or a call that is missing. A witness that is any good finds it.
/// </summary>
/// <param name="types">The types of the game.</param>
internal sealed class IlMistakes(WitnessTypes types)
{
	private static readonly Dictionary<CilCode, CilCode> Others = new()
	{
		[CilCode.Add] = CilCode.Sub,
		[CilCode.Sub] = CilCode.Add,
		[CilCode.Mul] = CilCode.Add,
		[CilCode.Div] = CilCode.Mul,
		[CilCode.Rem] = CilCode.Div,
		[CilCode.And] = CilCode.Or,
		[CilCode.Or] = CilCode.And,
		[CilCode.Xor] = CilCode.Or,
		[CilCode.Shl] = CilCode.Shr,
		[CilCode.Shr] = CilCode.Shr_Un,
		[CilCode.Shr_Un] = CilCode.Shr,
		[CilCode.Ceq] = CilCode.Clt,
		[CilCode.Clt] = CilCode.Cgt,
		[CilCode.Cgt] = CilCode.Clt,
		[CilCode.Clt_Un] = CilCode.Cgt_Un,
		[CilCode.Cgt_Un] = CilCode.Clt_Un,
		[CilCode.Brtrue] = CilCode.Brfalse,
		[CilCode.Brfalse] = CilCode.Brtrue,
		[CilCode.Brtrue_S] = CilCode.Brfalse_S,
		[CilCode.Brfalse_S] = CilCode.Brtrue_S,
		[CilCode.Beq] = CilCode.Bne_Un,
		[CilCode.Bne_Un] = CilCode.Beq,
		[CilCode.Beq_S] = CilCode.Bne_Un_S,
		[CilCode.Bne_Un_S] = CilCode.Beq_S,
		[CilCode.Blt] = CilCode.Ble,
		[CilCode.Ble] = CilCode.Blt,
		[CilCode.Bgt] = CilCode.Bge,
		[CilCode.Bge] = CilCode.Bgt,
		[CilCode.Blt_S] = CilCode.Ble_S,
		[CilCode.Ble_S] = CilCode.Blt_S,
		[CilCode.Bgt_S] = CilCode.Bge_S,
		[CilCode.Bge_S] = CilCode.Bgt_S,
		[CilCode.Conv_I4] = CilCode.Conv_I2,
		[CilCode.Conv_U1] = CilCode.Conv_I1,
		[CilCode.Conv_R4] = CilCode.Conv_I4,
	};

	/// <summary>
	/// Makes all mistakes that this class knows, each in a copy of the code.
	/// </summary>
	/// <returns>What is wrong, the instruction and the code.</returns>
	public IEnumerable<(string Description, int Position, IlBody Body)> GetAll(IlBody body, WitnessMethod method)
	{
		WitnessType[] arguments = CallingConvention.GetArgumentTypes(method, types);
		for (int i = 0; i < body.Steps.Length; i++)
		{
			foreach (IlBody.Step step in GetAll(body, body.Steps[i], arguments))
			{
				yield return ($"{i}: {step.Code} {step.Operand} for {body.Steps[i].Code} {body.Steps[i].Operand}", i, body.Replace(i, step));
			}
		}
	}

	private static bool IsCall(CilCode code)
	{
		return code is CilCode.Call or CilCode.Callvirt;
	}

	private static IEnumerable<IlBody.Step> GetAll(IlBody body, IlBody.Step step, WitnessType[] arguments)
	{
		if (Others.TryGetValue(step.Code, out CilCode other))
		{
			yield return new IlBody.Step(other, step.Operand);
		}
		switch (step.Operand)
		{
			case int number when step.Code.ToString().StartsWith("Ldc_I4", StringComparison.Ordinal):
				yield return new IlBody.Step(CilCode.Ldc_I4, unchecked(number + 1));
				break;
			case long number:
				yield return new IlBody.Step(step.Code, unchecked(number + 1));
				break;
			case float number:
				yield return new IlBody.Step(step.Code, number + 1);
				break;
			case double number:
				yield return new IlBody.Step(step.Code, number + 1);
				break;
			case string text:
				yield return new IlBody.Step(step.Code, $"{text}!");
				break;
			case WitnessField field:
				if (field.Owner.Fields.FirstOrDefault(f => f != field && f.Type == field.Type && f.IsStatic == field.IsStatic && !f.IsConstant && !f.IsOfThread) is { } neighbor)
				{
					yield return new IlBody.Step(step.Code, neighbor);
				}
				if (step.Code is CilCode.Stfld or CilCode.Stsfld)
				{
					// The pop instruction of the machine can take several values away.
					yield return new IlBody.Step(CilCode.Pop, step.Code is CilCode.Stfld ? 2 : 1);
				}
				break;
			case WitnessMethod called when called.Result.IsVoid && called.Name != ".ctor" && IsCall(step.Code):
				yield return new IlBody.Step(CilCode.Pop, called.Parameters.Length + (called.IsStatic ? 0 : 1));
				break;
			case int number when step.Code.ToString().StartsWith("Ldarg", StringComparison.Ordinal):
				if (Array.FindIndex(arguments, a => a == arguments[number]) is var argument && argument != number || (argument = Array.FindLastIndex(arguments, a => a == arguments[number])) != number)
				{
					yield return new IlBody.Step(CilCode.Ldarg, argument);
				}
				break;
			case int number when step.Code.ToString().StartsWith("Ldloc", StringComparison.Ordinal) && step.Code is not (CilCode.Ldloca or CilCode.Ldloca_S):
				if (Array.FindIndex(body.Locals, l => l == body.Locals[number]) is var local && local != number || (local = Array.FindLastIndex(body.Locals, l => l == body.Locals[number])) != number)
				{
					yield return new IlBody.Step(CilCode.Ldloc, local);
				}
				break;
		}
	}
}
