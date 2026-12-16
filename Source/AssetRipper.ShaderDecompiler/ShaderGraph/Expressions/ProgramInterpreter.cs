using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.Usil;
using System.Globalization;

namespace AssetRipper.ShaderDecompiler.ShaderGraph.Expressions;

/// <summary>
/// Runs a USIL program symbolically: every register lane holds an <see cref="SgExpression"/> of the program's inputs.
/// </summary>
/// <remarks>
/// <para>
/// Straight-line code and if/else blocks are followed exactly (a value set in a branch becomes a select on the branch
/// condition). Loops and switches are not unrolled: whatever they write becomes <see cref="SgOp.Unknown"/>, which keeps the
/// lighting loops of a forward pass from hiding the surface values computed before them. Comparisons and the masks built from
/// them are kept as booleans; integer arithmetic is followed as the integer operations of <see cref="SgIntegerOps"/>.
/// </para>
/// <para>
/// The program must have resource names applied (<see cref="Usil.Metadders.UsilResourceMetadder"/>) but constant buffer reads
/// must still be in register form: this class names them itself from <see cref="ShaderParameters"/>.
/// </para>
/// </remarks>
internal sealed partial class ProgramInterpreter
{
	/// <summary>
	/// The name of the constant buffer Shader Graph declares material properties in.
	/// </summary>
	public const string PerMaterialBuffer = "UnityPerMaterial";

	private readonly UShaderProgram program;
	private readonly ShaderParameters parameters;
	private readonly SgExpressionFactory factory;
	private readonly Func<int, int, SgExpression> readInput;
	private readonly IReadOnlySet<string> propertyNames;
	private readonly ProgramEvaluation result;

	private ProgramInterpreter(UShaderProgram program, ShaderParameters parameters, SgExpressionFactory factory, Func<int, int, SgExpression> readInput, IReadOnlySet<string> propertyNames)
	{
		this.program = program;
		this.parameters = parameters;
		this.factory = factory;
		this.readInput = readInput;
		this.propertyNames = propertyNames;
		result = new ProgramEvaluation(program);
	}

	/// <summary>
	/// The register file of one control flow path.
	/// </summary>
	private sealed class State
	{
		public Dictionary<(UsilOperandType Type, int Index), SgExpression[]> Registers { get; } = [];

		public bool Returned { get; set; }

		public State Clone()
		{
			State copy = new();
			foreach (KeyValuePair<(UsilOperandType, int), SgExpression[]> pair in Registers)
			{
				copy.Registers.Add(pair.Key, [.. pair.Value]);
			}
			return copy;
		}
	}

	/// <summary>
	/// Evaluates <paramref name="program"/>.
	/// </summary>
	/// <param name="program">The program, with resource names applied and constant buffer reads in register form.</param>
	/// <param name="parameters">The parameters, used to name constant buffer reads.</param>
	/// <param name="factory">The factory that creates the expressions.</param>
	/// <param name="readInput">Gives the value of input register lane (register, component).</param>
	/// <param name="propertyNames">The material property names; constant buffer members with these names become <see cref="SgSourceKind.Property"/> leaves.</param>
	public static ProgramEvaluation Evaluate(UShaderProgram program, ShaderParameters parameters, SgExpressionFactory factory, Func<int, int, SgExpression> readInput, IReadOnlySet<string> propertyNames)
	{
		ProgramInterpreter interpreter = new(program, parameters, factory, readInput, propertyNames);
		State state = new();
		interpreter.Run(0, program.Instructions.Count, state, null);
		foreach (KeyValuePair<(UsilOperandType Type, int Index), SgExpression[]> pair in state.Registers)
		{
			if (pair.Key.Type == UsilOperandType.OutputRegister)
			{
				interpreter.result.Outputs[pair.Key.Index] = pair.Value.Select(v => v.Op == SgOp.Unknown && v.Reason == UninitializedReason ? null : interpreter.FloatView(v)).ToArray();
			}
		}
		interpreter.result.HasUnsupportedInstructions = program.UnsupportedInstructions.Count > 0;
		return interpreter.result;
	}

	private const string UninitializedReason = "uninitialized";

	private List<UsilInstruction> Instructions => program.Instructions;

	private void Run(int start, int end, State state, SgExpression? path)
	{
		int i = start;
		while (i < end && !state.Returned)
		{
			UsilInstruction instruction = Instructions[i];
			switch (instruction.InstructionType)
			{
				case UsilInstructionType.IfTrue:
				case UsilInstructionType.IfFalse:
					{
						(int elseIndex, int endIndex) = FindIfEnd(i);
						SgExpression condition = Truthy(ReadTypeless(instruction.SrcOperands[0], 0, state));
						if (instruction.InstructionType == UsilInstructionType.IfFalse)
						{
							condition = factory.Not(condition);
						}
						State thenState = state.Clone();
						Run(i + 1, elseIndex >= 0 ? elseIndex : endIndex, thenState, And(path, condition));
						State elseState = state.Clone();
						if (elseIndex >= 0)
						{
							Run(elseIndex + 1, endIndex, elseState, And(path, factory.Not(condition)));
						}
						Merge(state, condition, thenState, elseState);
						i = endIndex + 1;
						continue;
					}
				case UsilInstructionType.Loop:
				case UsilInstructionType.ForLoop:
					{
						int endIndex = FindMatching(i, UsilInstructionType.Loop, UsilInstructionType.EndLoop);
						Invalidate(i + 1, endIndex, state, "loop", path);
						i = endIndex + 1;
						continue;
					}
				case UsilInstructionType.Switch:
					{
						int endIndex = FindMatching(i, UsilInstructionType.Switch, UsilInstructionType.EndSwitch);
						Invalidate(i + 1, endIndex, state, "switch", path);
						i = endIndex + 1;
						continue;
					}
				case UsilInstructionType.Discard:
					result.Discards.Add(path);
					break;
				case UsilInstructionType.Return:
					if (path is not null)
					{
						result.HasConditionalReturn = true;
					}
					state.Returned = true;
					break;
				case UsilInstructionType.Break:
				case UsilInstructionType.Continue:
				case UsilInstructionType.Comment:
				case UsilInstructionType.EndIf:
				case UsilInstructionType.Else:
					break;
				default:
					Execute(instruction, state);
					break;
			}
			i++;
		}
	}

	private SgExpression? And(SgExpression? path, SgExpression condition)
	{
		return path is null ? condition : factory.Logical(false, path, condition);
	}

	private (int ElseIndex, int EndIndex) FindIfEnd(int ifIndex)
	{
		int depth = 0;
		int elseIndex = -1;
		for (int i = ifIndex + 1; i < Instructions.Count; i++)
		{
			switch (Instructions[i].InstructionType)
			{
				case UsilInstructionType.IfTrue:
				case UsilInstructionType.IfFalse:
					depth++;
					break;
				case UsilInstructionType.Else when depth == 0:
					elseIndex = i;
					break;
				case UsilInstructionType.EndIf:
					if (depth == 0)
					{
						return (elseIndex, i);
					}
					depth--;
					break;
			}
		}
		return (elseIndex, Instructions.Count - 1);
	}

	private int FindMatching(int openIndex, UsilInstructionType open, UsilInstructionType close)
	{
		int depth = 0;
		for (int i = openIndex + 1; i < Instructions.Count; i++)
		{
			UsilInstructionType type = Instructions[i].InstructionType;
			if (type == open || (open == UsilInstructionType.Loop && type == UsilInstructionType.ForLoop))
			{
				depth++;
			}
			else if (type == close)
			{
				if (depth == 0)
				{
					return i;
				}
				depth--;
			}
		}
		return Instructions.Count - 1;
	}

	/// <summary>
	/// Makes every lane written between <paramref name="start"/> and <paramref name="end"/> unknown.
	/// </summary>
	private void Invalidate(int start, int end, State state, string reason, SgExpression? path)
	{
		for (int i = start; i < end; i++)
		{
			UsilInstruction instruction = Instructions[i];
			if (instruction.InstructionType == UsilInstructionType.Discard)
			{
				result.Discards.Add(And(path, factory.Unknown($"{reason} discard")));
			}
			if (instruction.DestOperand is { } dest && GetRegisterKey(dest) is { } key)
			{
				SgExpression[] lanes = GetRegister(state, key);
				foreach (int component in dest.Mask)
				{
					lanes[component & 3] = factory.Unknown(reason);
				}
			}
		}
	}

	private void Merge(State state, SgExpression condition, State thenState, State elseState)
	{
		HashSet<(UsilOperandType, int)> keys = [.. thenState.Registers.Keys, .. elseState.Registers.Keys];
		foreach ((UsilOperandType, int) key in keys)
		{
			SgExpression[] whenTrue = GetRegister(thenState, key);
			SgExpression[] whenFalse = GetRegister(elseState, key);
			SgExpression[] merged = new SgExpression[4];
			for (int lane = 0; lane < 4; lane++)
			{
				merged[lane] = factory.Select(condition, whenTrue[lane], whenFalse[lane]);
			}
			state.Registers[key] = merged;
		}
		if (thenState.Returned != elseState.Returned)
		{
			result.HasConditionalReturn = true;
		}
		state.Returned = thenState.Returned && elseState.Returned;
	}

	private SgExpression[] GetRegister(State state, (UsilOperandType, int) key)
	{
		if (!state.Registers.TryGetValue(key, out SgExpression[]? lanes))
		{
			lanes = [factory.Unknown(UninitializedReason), factory.Unknown(UninitializedReason), factory.Unknown(UninitializedReason), factory.Unknown(UninitializedReason)];
			state.Registers.Add(key, lanes);
		}
		return lanes;
	}

	private static (UsilOperandType, int)? GetRegisterKey(UsilOperand operand)
	{
		return operand.OperandType switch
		{
			UsilOperandType.TempRegister or UsilOperandType.OutputRegister => (operand.OperandType, operand.RegisterIndex),
			UsilOperandType.IndexableTempRegister when operand.ArrayRelative is null => (operand.OperandType, operand.RegisterIndex * 4096 + operand.ArrayIndex),
			UsilOperandType.OutputDepth or UsilOperandType.OutputDepthGreaterEqual or UsilOperandType.OutputDepthLessEqual
				or UsilOperandType.OutputCoverageMask or UsilOperandType.StencilRef => (operand.OperandType, 0),
			_ => null,
		};
	}

	private void Execute(UsilInstruction instruction, State state)
	{
		UsilOperand? dest = instruction.DestOperand;
		if (dest is null || dest.OperandType is UsilOperandType.Null or UsilOperandType.Comment)
		{
			return;
		}
		int laneCount = dest.Mask.Length;
		SgExpression[] values = new SgExpression[laneCount];
		List<UsilOperand> src = instruction.SrcOperands;

		switch (instruction.InstructionType)
		{
			case UsilInstructionType.DotProduct2:
			case UsilInstructionType.DotProduct3:
			case UsilInstructionType.DotProduct4:
				{
					int size = instruction.InstructionType switch
					{
						UsilInstructionType.DotProduct2 => 2,
						UsilInstructionType.DotProduct3 => 3,
						_ => 4,
					};
					List<SgExpression> products = new(size);
					for (int k = 0; k < size; k++)
					{
						products.Add(factory.Multiply(Read(src[0], k, state), Read(src[1], k, state)));
					}
					SgExpression dot = factory.Add(products);
					Array.Fill(values, dot);
				}
				break;
			case UsilInstructionType.Sample:
			case UsilInstructionType.SampleLODBias:
			case UsilInstructionType.SampleLOD:
			case UsilInstructionType.SampleDerivative:
				SampleTexture(instruction, state, values);
				break;
			case UsilInstructionType.LoadResource:
				LoadTexel(instruction, state, values);
				break;
			default:
				for (int i = 0; i < laneCount; i++)
				{
					values[i] = ExecuteLane(instruction, src, i, state);
				}
				break;
		}

		if (instruction.Saturate)
		{
			for (int i = 0; i < laneCount; i++)
			{
				values[i] = values[i].IsBoolean ? values[i] : factory.Unary(SgOp.Saturate, values[i]);
			}
		}

		if (GetRegisterKey(dest) is not { } key)
		{
			return;
		}
		SgExpression[] lanes = GetRegister(state, key);
		for (int i = 0; i < laneCount; i++)
		{
			lanes[dest.Mask[i] & 3] = values[i];
		}
	}

	private SgExpression ExecuteLane(UsilInstruction instruction, List<UsilOperand> src, int i, State state)
	{
		UsilInstructionType type = instruction.InstructionType;
		if (TryExecuteInteger(instruction, src, i, state, out SgExpression? integer))
		{
			return integer;
		}
		if (instruction.IsIntVariant && type is not (UsilInstructionType.Equal or UsilInstructionType.NotEqual or UsilInstructionType.LessThan
			or UsilInstructionType.LessThanOrEqual or UsilInstructionType.GreaterThan or UsilInstructionType.GreaterThanOrEqual))
		{
			return factory.Unknown("integer arithmetic");
		}

		switch (type)
		{
			case UsilInstructionType.Move:
				return ReadTypeless(src[0], i, state);
			case UsilInstructionType.MoveConditional:
				return factory.Select(Truthy(ReadTypeless(src[0], i, state)), ReadTypeless(src[1], i, state), ReadTypeless(src[2], i, state));
			case UsilInstructionType.Add:
				return factory.Add(Read(src[0], i, state), Read(src[1], i, state));
			case UsilInstructionType.Subtract:
				return factory.Subtract(Read(src[0], i, state), Read(src[1], i, state));
			case UsilInstructionType.Multiply:
				return factory.Multiply(Read(src[0], i, state), Read(src[1], i, state));
			case UsilInstructionType.Divide:
				return factory.Divide(Read(src[0], i, state), Read(src[1], i, state));
			case UsilInstructionType.MultiplyAdd:
				return factory.Add(factory.Multiply(Read(src[0], i, state), Read(src[1], i, state)), Read(src[2], i, state));
			case UsilInstructionType.Minimum:
				return factory.MinMax(false, Read(src[0], i, state), Read(src[1], i, state));
			case UsilInstructionType.Maximum:
				return factory.MinMax(true, Read(src[0], i, state), Read(src[1], i, state));
			case UsilInstructionType.Negate:
				return factory.Negate(Read(src[0], i, state));
			case UsilInstructionType.SquareRoot:
				return factory.Unary(SgOp.SquareRoot, Read(src[0], i, state));
			case UsilInstructionType.SquareRootReciprocal:
				return factory.Unary(SgOp.ReciprocalSquareRoot, Read(src[0], i, state));
			case UsilInstructionType.Reciprocal:
				return factory.Unary(SgOp.Reciprocal, Read(src[0], i, state));
			case UsilInstructionType.Logarithm2:
				return factory.Unary(SgOp.Logarithm2, Read(src[0], i, state));
			case UsilInstructionType.Exponent2:
				return factory.Unary(SgOp.Exponent2, Read(src[0], i, state));
			case UsilInstructionType.Sine:
				return factory.Unary(SgOp.Sine, Read(src[0], i, state));
			case UsilInstructionType.Cosine:
				return factory.Unary(SgOp.Cosine, Read(src[0], i, state));
			case UsilInstructionType.Fractional:
				return factory.Unary(SgOp.Fraction, Read(src[0], i, state));
			case UsilInstructionType.Floor:
				return factory.Unary(SgOp.Floor, Read(src[0], i, state));
			case UsilInstructionType.Ceiling:
				return factory.Unary(SgOp.Ceiling, Read(src[0], i, state));
			case UsilInstructionType.Round:
				return factory.Unary(SgOp.Round, Read(src[0], i, state));
			case UsilInstructionType.Truncate:
				return factory.Unary(SgOp.Truncate, Read(src[0], i, state));
			case UsilInstructionType.DerivativeRenderTargetX:
			case UsilInstructionType.DerivativeRenderTargetXCoarse:
			case UsilInstructionType.DerivativeRenderTargetXFine:
				return factory.Unary(SgOp.DdX, Read(src[0], i, state));
			case UsilInstructionType.DerivativeRenderTargetY:
			case UsilInstructionType.DerivativeRenderTargetYCoarse:
			case UsilInstructionType.DerivativeRenderTargetYFine:
				return factory.Unary(SgOp.DdY, Read(src[0], i, state));
			case UsilInstructionType.Equal:
				return Compare(SgCompare.Equal, instruction, src, i, state);
			case UsilInstructionType.NotEqual:
				return Compare(SgCompare.NotEqual, instruction, src, i, state);
			case UsilInstructionType.LessThan:
				return Compare(SgCompare.Less, instruction, src, i, state);
			case UsilInstructionType.LessThanOrEqual:
				return Compare(SgCompare.LessEqual, instruction, src, i, state);
			case UsilInstructionType.GreaterThan:
				return Compare(SgCompare.Greater, instruction, src, i, state);
			case UsilInstructionType.GreaterThanOrEqual:
				return Compare(SgCompare.GreaterEqual, instruction, src, i, state);
			case UsilInstructionType.And:
				return BitwiseAnd(AsMask(ReadTypeless(src[0], i, state)), AsMask(ReadTypeless(src[1], i, state)))
					?? factory.Integer(SgOp.BitAnd, ReadInteger(src[0], i, state), ReadInteger(src[1], i, state));
			case UsilInstructionType.Or:
				{
					SgExpression left = AsMask(ReadTypeless(src[0], i, state));
					SgExpression right = AsMask(ReadTypeless(src[1], i, state));
					return left.IsBoolean && right.IsBoolean
						? factory.Logical(true, left, right)
						: factory.Integer(SgOp.BitOr, ReadInteger(src[0], i, state), ReadInteger(src[1], i, state));
				}
			case UsilInstructionType.Not:
				{
					SgExpression value = AsMask(ReadTypeless(src[0], i, state));
					return value.IsBoolean ? factory.Not(value) : factory.Integer(SgOp.BitNot, ReadInteger(src[0], i, state));
				}
			case UsilInstructionType.IntToFloat:
			case UsilInstructionType.UIntToFloat:
				return factory.Unknown("integer conversion");
			default:
				return factory.Unknown(type.ToString());
		}
	}

	private SgExpression Compare(SgCompare relation, UsilInstruction instruction, List<UsilOperand> src, int i, State state)
	{
		if (instruction.IsIntVariant)
		{
			return factory.IntegerCompare(relation, ReadInteger(src[0], i, state), ReadInteger(src[1], i, state), instruction.IsIntUnsigned);
		}
		return factory.Compare(relation, Read(src[0], i, state), Read(src[1], i, state), false);
	}

	/// <summary>
	/// <c>and</c> of a comparison mask with a value selects the value or zero; FXC uses it to turn comparisons into numbers.
	/// </summary>
	/// <returns>The logical and or the selection, or null when neither operand is a boolean.</returns>
	private SgExpression? BitwiseAnd(SgExpression left, SgExpression right)
	{
		if (left.IsBoolean && right.IsBoolean)
		{
			return factory.Logical(false, left, right);
		}
		if (left.IsBoolean)
		{
			return factory.Select(left, right, factory.Constant(0));
		}
		if (right.IsBoolean)
		{
			return factory.Select(right, left, factory.Constant(0));
		}
		return null;
	}

	/// <summary>
	/// The condition "the bits of <paramref name="value"/> are not zero".
	/// </summary>
	/// <remarks>
	/// A selection between two constants, one with bits and one without, is true exactly when its condition selects the one
	/// with bits, so the condition is used directly; FXC writes such selections when it turns a comparison into a number.
	/// </remarks>
	private SgExpression Truthy(SgExpression value)
	{
		if (value.IsBoolean)
		{
			return value;
		}
		if (value.Op == SgOp.Select && SgIntegerOps.TryGetBits(value.Children[1], out uint whenTrue) && SgIntegerOps.TryGetBits(value.Children[2], out uint whenFalse)
			&& (whenTrue == 0) != (whenFalse == 0))
		{
			return whenTrue != 0 ? value.Children[0] : factory.Not(value.Children[0]);
		}
		return factory.Compare(SgCompare.NotEqual, value, factory.Constant(0), true);
	}

	private void SampleTexture(UsilInstruction instruction, State state, SgExpression[] values)
	{
		List<UsilOperand> src = instruction.SrcOperands;
		UsilOperand address = src[0];
		UsilOperand resource = src[1];
		UsilOperand sampler = src[2];
		program.Resources.TryGetValue(resource.RegisterIndex, out UsilResource? declared);
		int coordinates = declared?.SampleCoordinateCount ?? 2;
		int dimension = declared?.Type switch
		{
			UsilResourceType.Texture3D => 3,
			UsilResourceType.TextureCube or UsilResourceType.TextureCubeArray => 4,
			UsilResourceType.Texture2DArray => 5,
			_ => 2,
		};
		SgSampleKind kind = instruction.InstructionType switch
		{
			UsilInstructionType.SampleLODBias => SgSampleKind.Bias,
			UsilInstructionType.SampleLOD => SgSampleKind.Level,
			UsilInstructionType.SampleDerivative => SgSampleKind.Gradient,
			_ => SgSampleKind.Sample,
		};

		List<SgExpression> arguments = [];
		for (int k = 0; k < coordinates; k++)
		{
			arguments.Add(Read(address, k, state));
		}
		switch (kind)
		{
			case SgSampleKind.Bias:
			case SgSampleKind.Level:
				arguments.Add(Read(src[3], 0, state));
				break;
			case SgSampleKind.Gradient:
				{
					int gradientLanes = declared?.OffsetCount ?? 2;
					for (int k = 0; k < gradientLanes; k++)
					{
						arguments.Add(Read(src[3], k, state));
					}
					for (int k = 0; k < gradientLanes; k++)
					{
						arguments.Add(Read(src[4], k, state));
					}
				}
				break;
		}

		string textureName = resource.MetadataName ?? $"t{resource.RegisterIndex.ToString(CultureInfo.InvariantCulture)}";
		string samplerName = sampler.MetadataName ?? $"s{sampler.RegisterIndex.ToString(CultureInfo.InvariantCulture)}";
		SgTexture texture = new(textureName, samplerName, kind, coordinates, dimension);
		SgExpression[] argumentArray = [.. arguments];
		bool hasOffset = instruction.TexelOffset is { } offset && offset.Any(o => o != 0);
		for (int i = 0; i < values.Length; i++)
		{
			values[i] = hasOffset
				? factory.Unknown("texel offset sample")
				: factory.Sample(texture, resource.Mask.Length > i ? resource.Mask[i] & 3 : i, argumentArray);
		}
	}

	/// <summary>
	/// Reads lane <paramref name="i"/> of an operand as a float operation reads it (see <see cref="FloatView"/>), with its modifiers.
	/// </summary>
	private SgExpression Read(UsilOperand operand, int i, State state)
	{
		SgExpression value = FloatView(ReadRaw(operand, i, state));
		if (operand.AbsoluteValue)
		{
			value = factory.Unary(SgOp.Absolute, value);
		}
		if (operand.Negative)
		{
			value = factory.Negate(value);
		}
		return value;
	}

	private SgExpression ReadRaw(UsilOperand operand, int i, State state)
	{
		switch (operand.OperandType)
		{
			case UsilOperandType.ImmediateFloat:
				return factory.Constant(operand.ImmFloat[Math.Min(i, operand.ImmFloat.Length - 1)]);
			case UsilOperandType.ImmediateInt:
				{
					// Bits that are not an ordinary float (small integers, -0, NaN and infinity) stay bits, which a float constant
					// would not keep.
					int bits = operand.ImmInt[Math.Min(i, operand.ImmInt.Length - 1)];
					float value = BitConverter.Int32BitsToSingle(bits);
					return float.IsNormal(value) || bits == 0 ? factory.Constant(value) : factory.IntegerConstant(unchecked((uint)bits));
				}
			case UsilOperandType.TempRegister:
			case UsilOperandType.OutputRegister:
				return GetRegister(state, (operand.OperandType, operand.RegisterIndex))[Lane(operand, i)];
			case UsilOperandType.IndexableTempRegister:
				return operand.ArrayRelative is null
					? GetRegister(state, (operand.OperandType, operand.RegisterIndex * 4096 + operand.ArrayIndex))[Lane(operand, i)]
					: factory.Unknown("dynamically indexed temporary");
			case UsilOperandType.InputRegister:
				return readInput(operand.RegisterIndex, Lane(operand, i));
			case UsilOperandType.ConstantBuffer:
				return ReadConstantBuffer(operand, Lane(operand, i));
			default:
				return factory.Unknown(operand.OperandType.ToString());
		}
	}

	private static int Lane(UsilOperand operand, int i)
	{
		if (operand.Mask.Length == 0)
		{
			return i & 3;
		}
		return operand.Mask[Math.Min(i, operand.Mask.Length - 1)] & 3;
	}

	private SgExpression ReadConstantBuffer(UsilOperand operand, int component)
	{
		if (operand.ArrayRelative is not null)
		{
			return factory.Unknown("dynamically indexed constant");
		}
		ConstantBuffer? buffer = parameters.FindConstantBufferByRegister(operand.RegisterIndex);
		if (buffer is null && parameters.ConstantBufferBindings.Count == 0 && operand.RegisterIndex >= 0 && operand.RegisterIndex < parameters.ConstantBuffers.Count)
		{
			buffer = parameters.ConstantBuffers[operand.RegisterIndex];
		}
		if (buffer is null)
		{
			return factory.Unknown($"cb{operand.RegisterIndex.ToString(CultureInfo.InvariantCulture)}");
		}
		int address = operand.ArrayIndex * 16 + component * 4;
		if (!TryResolveMember(buffer, address, out string name, out int memberComponent))
		{
			return factory.Unknown($"{buffer.Name}+{address.ToString(CultureInfo.InvariantCulture)}");
		}
		bool isProperty = propertyNames.Contains(name)
			|| (string.Equals(buffer.Name, PerMaterialBuffer, StringComparison.Ordinal) && !IsTextureDerivedName(name));
		return factory.Source(new SgSource(isProperty ? SgSourceKind.Property : SgSourceKind.Global, name, memberComponent));
	}

	/// <summary>
	/// Whether <paramref name="name"/> is a value Unity derives from a texture property, such as <c>_MainTex_ST</c>.
	/// </summary>
	public static bool IsTextureDerivedName(string name)
	{
		return name.EndsWith("_ST", StringComparison.Ordinal) || name.EndsWith("_TexelSize", StringComparison.Ordinal) || name.EndsWith("_HDR", StringComparison.Ordinal);
	}

	/// <summary>
	/// Finds the member of <paramref name="buffer"/> at byte <paramref name="address"/>.
	/// </summary>
	/// <param name="buffer">The constant buffer.</param>
	/// <param name="address">The byte offset in the buffer.</param>
	/// <param name="name">The member name, with an array index when the member is an array.</param>
	/// <param name="component">The vector component, or <c>row * 4 + column</c> for matrices.</param>
	public static bool TryResolveMember(ConstantBuffer buffer, int address, out string name, out int component)
	{
		foreach (ConstantBufferParameter parameter in buffer.Parameters)
		{
			int elementCount = Math.Max(parameter.ArraySize, 1);
			int registersPerElement = parameter.IsMatrix ? Math.Max(Math.Max(parameter.Rows, parameter.Columns), 1) : 1;
			int componentBytes = parameter.IsMatrix
				? registersPerElement * 4
				: Math.Max(parameter.Columns == 1 ? parameter.Rows : parameter.Rows * parameter.Columns, 1) * 4;
			int end = parameter.IsMatrix || elementCount > 1
				? parameter.Index + (elementCount * registersPerElement - 1) * 16 + componentBytes
				: parameter.Index + componentBytes;
			if (address < parameter.Index || address >= end)
			{
				continue;
			}
			int offset = address - parameter.Index;
			int registerOffset = offset / 16;
			int lane = (offset % 16) / 4;
			if (parameter.IsMatrix)
			{
				// Unity stores matrices column-major: each register is one column, each lane one row.
				int element = registerOffset / registersPerElement;
				int column = registerOffset % registersPerElement;
				name = parameter.ArraySize > 0 ? $"{parameter.Name}[{element.ToString(CultureInfo.InvariantCulture)}]" : parameter.Name;
				component = lane * 4 + column;
				return true;
			}
			if (elementCount > 1)
			{
				name = $"{parameter.Name}[{registerOffset.ToString(CultureInfo.InvariantCulture)}]";
				component = lane;
				return lane < componentBytes / 4;
			}
			name = parameter.Name;
			component = offset / 4;
			return true;
		}
		name = string.Empty;
		component = 0;
		return false;
	}
}
