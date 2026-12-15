using AssetRipper.ShaderDecompiler.Metal.Syntax;

namespace AssetRipper.ShaderDecompiler.Metal;

/// <summary>
/// Translates MSL atomic functions (<c>atomic_fetch_add_explicit</c> and the others) to HLSL <c>Interlocked*</c> intrinsics.
/// </summary>
/// <remarks>
/// <para>
/// Both compilers point the atomic function at the memory with a cast: HLSLcc writes
/// <c>reinterpret_cast&lt;device atomic_int *&gt;(&amp;_Buffer[i].value[j])</c>, SPIRV-Cross
/// <c>(device atomic_uint*)&amp;_Buffer._m0[i]</c>. The memory itself is the HLSL destination; for a raw buffer it is the byte
/// address of the buffer's <c>Interlocked*</c> method. The memory order is ignored: Direct3D's atomics are relaxed as well.
/// </para>
/// <para>
/// MSL returns the previous value, HLSL writes it to an out parameter. A call whose value is unused becomes a statement;
/// otherwise the call is placed before the statement that reads it, writing into a new local (see
/// <see cref="MslStageContext.HoistedStatements"/>). HLSL chooses signed or unsigned minimum and maximum from the type of the
/// memory, so a signed operation on unsigned memory cannot be written and is reported. An atomic in an operand MSL evaluates only
/// conditionally (a branch of <c>?:</c>, the right operand of <c>&amp;&amp;</c> or <c>||</c>) is reported as well, since HLSL
/// evaluates every operand.
/// </para>
/// <para>
/// MSL's compare and exchange writes the current value to its expected value when the values differ and returns whether they
/// were equal; HLSL's writes the previous value to its out parameter in either case. Passing the expected value as that
/// parameter does both. SPIRV-Cross repeats its weak exchange in a loop to make it strong
/// (see <see cref="MslStatementTranslator"/>); HLSL's exchange is strong already.
/// </para>
/// </remarks>
internal sealed class MslAtomicFunctions(MslStageContext context, MslExpressionTranslator translator)
{
	/// <summary>
	/// The prefix of the locals that receive the previous values.
	/// </summary>
	public const string TemporaryPrefix = "mtl_atomic";

	/// <summary>
	/// The memory an atomic function works on.
	/// </summary>
	/// <param name="Target">The HLSL destination, or for a raw buffer the buffer name.</param>
	/// <param name="Address">For a raw buffer, the byte address; null otherwise.</param>
	/// <param name="MemoryType">The scalar type of the memory.</param>
	/// <param name="AtomicType">The scalar type of the atomic the cast names, which decides the signedness of the operation.</param>
	private sealed record class Destination(string Target, string? Address, MslScalarType MemoryType, MslScalarType AtomicType)
	{
		public string Call(string method, IEnumerable<string> arguments)
		{
			return Address is null
				? $"Interlocked{method}({string.Join(", ", arguments.Prepend(Target))})"
				: $"{Target}.Interlocked{method}({string.Join(", ", arguments.Prepend(Address))})";
		}

		public string Read => Address is null ? Target : $"{Target}.Load({Address})";

		/// <summary>
		/// The HLSL type of the value the operation returns: the memory's, which for a raw buffer is a word.
		/// </summary>
		public MslScalarType ResultType => MemoryType;
	}

	/// <summary>
	/// Whether <paramref name="name"/> is an MSL atomic function.
	/// </summary>
	public static bool IsAtomicFunction(string name)
	{
		return name.StartsWith("atomic_", StringComparison.Ordinal) && name.EndsWith("_explicit", StringComparison.Ordinal);
	}

	/// <summary>
	/// Translates an atomic function whose result is not used, as a statement without its semicolon.
	/// </summary>
	public string TranslateStatement(string name, IReadOnlyList<MslExpression> arguments)
	{
		return Translate(name, arguments, resultUsed: false).Text;
	}

	/// <summary>
	/// Translates an atomic function whose result is used.
	/// </summary>
	public MslEmitted Translate(string name, IReadOnlyList<MslExpression> arguments)
	{
		return Translate(name, arguments, resultUsed: true);
	}

	private MslEmitted Translate(string name, IReadOnlyList<MslExpression> arguments, bool resultUsed)
	{
		string operation = name["atomic_".Length..^"_explicit".Length];
		if (context.ConditionalOperandDepth > 0 && operation != "load")
		{
			// MSL skips the operation when the operand is not evaluated; HLSL would always perform it.
			return Unsupported($"{name} in an operand that is evaluated only conditionally");
		}
		if (arguments.Count > 0 && arguments[0] is MslIdentifierExpression counter && context.Counters.TryGetValue(counter.Name, out string? buffer))
		{
			return TranslateCounter(name, operation, buffer, arguments);
		}
		if (arguments.Count == 0 || ReadDestination(arguments[0]) is not { } destination)
		{
			return Unsupported($"{name} on memory that is not a buffer or texture element");
		}
		switch (operation)
		{
			case "load":
				return MslEmitted.Value(Convert(destination.Read, destination.ResultType, destination.AtomicType), MslType.CreateScalar(destination.AtomicType), MslPrecedence.Primary);
			case "store" when arguments.Count >= 2:
				{
					string stored = translator.Translate(arguments[1]).Wrap(MslPrecedence.Assignment);
					string text = destination.Address is null ? $"{destination.Target} = {stored}" : $"{destination.Target}.Store({destination.Address}, {stored})";
					return MslEmitted.Value(text, MslType.Void, MslPrecedence.Assignment);
				}
			case "compare_exchange_weak" or "compare_exchange_strong" when arguments.Count >= 3:
				return CompareExchange(destination, arguments, resultUsed);
		}

		string? method = operation switch
		{
			"fetch_add" or "fetch_sub" => "Add",
			"fetch_and" => "And",
			"fetch_or" => "Or",
			"fetch_xor" => "Xor",
			"fetch_min" => "Min",
			"fetch_max" => "Max",
			"exchange" => "Exchange",
			_ => null,
		};
		if (method is null || arguments.Count < 2)
		{
			return Unsupported($"atomic function {name}");
		}
		context.RequiresShaderModel5 = true;
		MslEmitted operand = translator.Translate(arguments[1]);
		string value = operand.Wrap(MslPrecedence.Assignment);
		if (operation == "fetch_sub")
		{
			value = destination.AtomicType == MslScalarType.UInt ? $"0u - {operand.Wrap(MslPrecedence.Multiplicative)}" : $"-{operand.Wrap(MslPrecedence.Unary)}";
		}
		if (method is "Min" or "Max")
		{
			if (destination.Address is not null)
			{
				// The byte address buffer methods take the signedness from the value.
				value = $"({MslType.GetHlslScalarName(destination.AtomicType)}){WrapCast(value)}";
			}
			else if (destination.MemoryType != destination.AtomicType && destination.MemoryType is MslScalarType.Int or MslScalarType.UInt)
			{
				context.ReportUnsupported($"{name} on memory of the other signedness");
			}
		}
		string resultType = MslType.GetHlslScalarName(destination.ResultType);
		if (!resultUsed)
		{
			if (method != "Exchange")
			{
				return MslEmitted.Value(destination.Call(method, [value]), MslType.Void, MslPrecedence.Postfix);
			}
			// HLSL's exchange always writes the previous value out.
			string unused = context.CreateTemporaryName(TemporaryPrefix);
			return MslEmitted.Value($"{resultType} {unused}; {destination.Call(method, [value, unused])}", MslType.Void, MslPrecedence.Comma);
		}
		string previous = context.CreateTemporaryName(TemporaryPrefix);
		if (!Hoist($"{resultType} {previous}") || !Hoist(destination.Call(method, [value, previous])))
		{
			return Unsupported($"{name} where its result cannot be read");
		}
		return MslEmitted.Value(Convert(previous, destination.ResultType, destination.AtomicType), MslType.CreateScalar(destination.AtomicType), MslPrecedence.Primary);
	}

	/// <summary>
	/// An atomic on the hidden counter of a buffer: adding 1 is <c>IncrementCounter</c> (an append), subtracting 1
	/// <c>DecrementCounter</c> (a consume), which returns the new count where MSL returns the previous one.
	/// </summary>
	private MslEmitted TranslateCounter(string name, string operation, string buffer, IReadOnlyList<MslExpression> arguments)
	{
		context.RequiresShaderModel5 = true;
		bool one = arguments.Count > 1 && context.Constants.TryEvaluate(arguments[1]) is { Integer: 1 };
		return (operation, one) switch
		{
			("fetch_add", true) => MslEmitted.Value($"{buffer}.IncrementCounter()", MslType.UInt, MslPrecedence.Postfix),
			("fetch_sub", true) => MslEmitted.Value($"{buffer}.DecrementCounter() + 1u", MslType.UInt, MslPrecedence.Additive),
			_ => Unsupported($"{name} on the counter of {buffer}"),
		};
	}

	private MslEmitted CompareExchange(Destination destination, IReadOnlyList<MslExpression> arguments, bool resultUsed)
	{
		context.RequiresShaderModel5 = true;
		MslExpression expectedPointer = arguments[1];
		if (expectedPointer is not MslUnaryExpression { Operator: "&" } addressOf)
		{
			return Unsupported("atomic compare and exchange with an expected value that is not a variable");
		}
		string expected = translator.Translate(addressOf.Operand).Wrap(MslPrecedence.Assignment);
		string desired = translator.Translate(arguments[2]).Wrap(MslPrecedence.Assignment);
		if (!resultUsed)
		{
			return MslEmitted.Value(destination.Call("CompareExchange", [expected, desired, expected]), MslType.Void, MslPrecedence.Postfix);
		}
		// The result is whether the exchange happened: the previous value equals the expected value.
		string compared = context.CreateTemporaryName(TemporaryPrefix);
		string type = MslType.GetHlslScalarName(destination.ResultType);
		if (!Hoist($"{type} {compared} = {expected}") || !Hoist(destination.Call("CompareExchange", [compared, desired, expected])))
		{
			return Unsupported("atomic compare and exchange where its result cannot be read");
		}
		return MslEmitted.Value($"{expected} == {compared}", MslType.Bool, MslPrecedence.Equality);
	}

	/// <summary>
	/// Places <paramref name="statement"/> before the statement being translated, or returns false where that is not possible.
	/// </summary>
	private bool Hoist(string statement)
	{
		if (context.HoistedStatements is not { } statements)
		{
			return false;
		}
		statements.Add(statement.EndsWith(';') ? statement : statement + ";");
		return true;
	}

	private static string Convert(string value, MslScalarType from, MslScalarType to)
	{
		return from == to || to == MslScalarType.Unknown ? value : $"({MslType.GetHlslScalarName(to)}){value}";
	}

	private static string WrapCast(string value)
	{
		return value.All(c => char.IsLetterOrDigit(c) || c is '_' or '.') ? value : $"({value})";
	}

	/// <summary>
	/// Reads the memory an atomic function points at, through the casts and the address-of operator.
	/// </summary>
	private Destination? ReadDestination(MslExpression pointer)
	{
		MslScalarType atomicType = MslScalarType.Unknown;
		MslExpression current = pointer;
		while (true)
		{
			switch (current)
			{
				case MslCallExpression { FunctionName: "reinterpret_cast" or "static_cast", Arguments.Count: 1, TemplateArguments.Count: 1 } cast:
					atomicType = GetAtomicType(cast.TemplateArguments[0].Name, atomicType);
					current = cast.Arguments[0];
					continue;
				case MslCastExpression cast:
					atomicType = GetAtomicType(cast.Type.Name, atomicType);
					current = cast.Operand;
					continue;
				case MslUnaryExpression { Operator: "&" } addressOf:
					return Read(addressOf.Operand, atomicType);
				default:
					return null;
			}
		}
	}

	private Destination? Read(MslExpression memory, MslScalarType atomicType)
	{
		MslEmitted target = translator.TranslateSpecial(memory);
		if (target.Kind == MslValueKind.RawBufferElement)
		{
			MslScalarType type = atomicType == MslScalarType.Unknown ? MslScalarType.UInt : atomicType;
			return new Destination(target.MatrixText, target.ColumnText, MslScalarType.UInt, type);
		}
		MslEmitted value = target.AsValue();
		if (value.Kind != MslValueKind.Value)
		{
			return null;
		}
		MslScalarType memoryType = value.Type.Kind == MslTypeKind.Scalar ? value.Type.Scalar : MslScalarType.Unknown;
		if (atomicType == MslScalarType.Unknown)
		{
			atomicType = memoryType == MslScalarType.Unknown ? MslScalarType.UInt : memoryType;
		}
		if (memoryType == MslScalarType.Unknown)
		{
			memoryType = atomicType;
		}
		return new Destination(value.Text, null, memoryType, atomicType);
	}

	private static MslScalarType GetAtomicType(string typeName, MslScalarType current)
	{
		return typeName switch
		{
			"atomic_int" => MslScalarType.Int,
			"atomic_uint" => MslScalarType.UInt,
			_ => current,
		};
	}

	private MslEmitted Unsupported(string construct)
	{
		context.ReportUnsupported(construct);
		return MslEmitted.Value($"0 /* unsupported: {construct} */", MslType.Unknown, MslPrecedence.Primary);
	}
}
