using AssetRipper.ShaderDecompiler.Usil;
using AssetRipper.ShaderDecompiler.Usil.Readability;
using System.Text.RegularExpressions;

namespace AssetRipper.ShaderDecompiler.Hlsl;

/// <summary>
/// Writes the values that <see cref="UsilExpressionFolder"/> marked as expressions inside the operand that reads them.
/// </summary>
/// <remarks>
/// <para>
/// An inlined instruction is written at its own place in capture mode: its writer runs as usual, but the value it would
/// assign is kept instead of written. The operand that reads it later gets the kept expression, see
/// <see cref="HlslInlineExpression"/>.
/// </para>
/// <para>
/// The folder moved other values past later writes on the assumption that every marked value is inlined, so inlining is
/// all or nothing: when an instruction's writer would write anything but one assignment, or a kept expression is not
/// written exactly once, the function is written again without inlining.
/// </para>
/// <para>
/// An inlined expression is put in parentheses unless it is a primary, unary or multiplicative expression, which every
/// operator context of the writer either accepts as it is or parenthesizes itself, so the nesting never changes the order
/// of evaluation.
/// </para>
/// </remarks>
internal sealed partial class UShaderFunctionToHlsl
{
	private const string MaskSuffix = $") ? {TrueMask} : 0u";

	private readonly Dictionary<UsilInstruction, HlslInlineExpression> inlineExpressions = new(ReferenceEqualityComparer.Instance);
	private bool inliningEnabled = true;
	private bool inliningFailed;
	private InlineCapture? capture;

	/// <summary>
	/// The value an instruction's writer assigned in capture mode, or the reason it cannot be inlined.
	/// </summary>
	private sealed class InlineCapture
	{
		public string? Value { get; set; }

		public UsilValueKind Kind { get; set; }

		public bool Failed { get; set; }

		/// <summary>
		/// Whether the writer wrote one scalar for every destination component, whatever it read.
		/// </summary>
		public bool Scalar { get; set; }
	}

	/// <summary>
	/// Writes the function with inlined expressions, or without them when an expression was not written exactly once.
	/// </summary>
	private string WriteFunctionWithInlining()
	{
		inliningEnabled = program.Instructions.Any(i => i.IsInlined);
		inliningFailed = false;
		inlineExpressions.Clear();
		string text = WriteFunctionBody();
		if (inliningEnabled && (inliningFailed || inlineExpressions.Values.Any(e => e.Writes != 1 || e.Invalid)))
		{
			inliningEnabled = false;
			inlineExpressions.Clear();
			text = WriteFunctionBody();
		}
		return inliningEnabled ? RemoveUnusedTemporaries(RemoveArgumentParentheses(text)) : RemoveUnusedTemporaries(text);
	}

	/// <summary>
	/// Removes the parentheses around whole function arguments, such as <c>normalize((a - b))</c>, which the inlined
	/// expressions bring along: an argument is a complete expression, so the parentheses change nothing.
	/// </summary>
	private static string RemoveArgumentParentheses(string text)
	{
		string[] lines = text.Split('\n');
		for (int i = 0; i < lines.Length; i++)
		{
			if (!lines[i].Contains("//", StringComparison.Ordinal))
			{
				lines[i] = RemoveArgumentParenthesesFromLine(lines[i]);
			}
		}
		return string.Join('\n', lines);
	}

	private static string RemoveArgumentParenthesesFromLine(string line)
	{
		int position = 0;
		while (position < line.Length)
		{
			int open = line.IndexOf('(', position);
			if (open < 0)
			{
				break;
			}
			position = open + 1;
			int close = FindClosingParenthesis(line, open);
			if (close < 0 || !IsWholeCallArgument(line, open, close) || HasTopLevelComma(line, open + 1, close))
			{
				continue;
			}
			line = string.Concat(line.AsSpan(0, open), line.AsSpan(open + 1, close - open - 1), line.AsSpan(close + 1));
			position = open;
		}
		return line;
	}

	/// <summary>
	/// Whether the parentheses from <paramref name="open"/> to <paramref name="close"/> enclose one whole argument of a
	/// function call: they follow the call's opening parenthesis or a comma, and a comma or the call's closing parenthesis
	/// follows them.
	/// </summary>
	private static bool IsWholeCallArgument(string line, int open, int close)
	{
		bool before = (open >= 2 && line[open - 1] == '(' && IsIdentifierCharacter(line[open - 2]))
			|| (open >= 2 && line[open - 2] == ',' && line[open - 1] == ' ' && IsInCall(line, open - 2));
		bool after = close + 1 < line.Length && line[close + 1] is ',' or ')';
		return before && after;
	}

	/// <summary>
	/// Whether the comma at <paramref name="comma"/> separates the arguments of a function call.
	/// </summary>
	private static bool IsInCall(string line, int comma)
	{
		int depth = 0;
		for (int i = comma - 1; i >= 0; i--)
		{
			char c = line[i];
			if (c is ')' or ']')
			{
				depth++;
			}
			else if (c is '(' or '[')
			{
				if (depth == 0)
				{
					return c == '(' && i > 0 && IsIdentifierCharacter(line[i - 1]);
				}
				depth--;
			}
		}
		return false;
	}

	private static bool IsIdentifierCharacter(char c)
	{
		return char.IsAsciiLetterOrDigit(c) || c == '_';
	}

	private static int FindClosingParenthesis(string line, int open)
	{
		int depth = 0;
		for (int i = open; i < line.Length; i++)
		{
			if (line[i] is '(' or '[')
			{
				depth++;
			}
			else if (line[i] is ')' or ']')
			{
				depth--;
				if (depth == 0)
				{
					return line[i] == ')' ? i : -1;
				}
			}
		}
		return -1;
	}

	private static bool HasTopLevelComma(string line, int start, int end)
	{
		int depth = 0;
		for (int i = start; i < end; i++)
		{
			char c = line[i];
			if (c is '(' or '[')
			{
				depth++;
			}
			else if (c is ')' or ']')
			{
				depth--;
			}
			else if (c == ',' && depth == 0)
			{
				return true;
			}
		}
		return false;
	}

	/// <summary>
	/// Writes one instruction of the function: an inlined instruction is kept as an expression, and the operands that read
	/// kept expressions get them for the time the instruction is written.
	/// </summary>
	private void WriteInstructionWithInlining(UsilInstruction inst)
	{
		if (!inliningEnabled)
		{
			WriteInstruction(inst);
			return;
		}
		List<(int Index, UsilOperand Original)>? replaced = null;
		for (int i = 0; i < inst.SrcOperands.Count; i++)
		{
			UsilOperand source = inst.SrcOperands[i];
			if (source.InlinedDefinition is { } definition && inlineExpressions.TryGetValue(definition, out HlslInlineExpression? expression))
			{
				UsilOperand copy = new(source);
				copy.InlineExpression = expression;
				replaced ??= [];
				replaced.Add((i, source));
				inst.SrcOperands[i] = copy;
			}
		}
		try
		{
			if (!inst.IsInlined)
			{
				WriteInstruction(inst);
			}
			else if (!UsilInlining.CanInlineDefinition(inst) || !TryCapture(inst))
			{
				inliningFailed = true;
				WriteInstruction(inst);
			}
		}
		finally
		{
			foreach ((int index, UsilOperand original) in replaced ?? [])
			{
				inst.SrcOperands[index] = original;
			}
		}
	}

	/// <summary>
	/// Runs the instruction's writer in capture mode and keeps the expression it assigns.
	/// </summary>
	/// <returns>Whether the expression was kept; otherwise nothing was written and every kept expression is as before.</returns>
	private bool TryCapture(UsilInstruction inst)
	{
		int unhandled = UnhandledInstructions.Count;
		List<(HlslInlineExpression Expression, int Writes)> nested = [];
		foreach (UsilOperand source in inst.SrcOperands)
		{
			if (source.InlineExpression is { } expression)
			{
				nested.Add((expression, expression.Writes));
			}
		}
		InlineCapture result = new();
		capture = result;
		try
		{
			WriteInstruction(inst);
		}
		finally
		{
			capture = null;
		}
		if (result.Failed || result.Value is null || result.Kind == UsilValueKind.Bool
			|| UnhandledInstructions.Count != unhandled)
		{
			UnhandledInstructions.RemoveRange(unhandled, UnhandledInstructions.Count - unhandled);
			foreach ((HlslInlineExpression expression, int writes) in nested)
			{
				expression.Writes = writes;
			}
			return false;
		}
		inlineExpressions[inst] = new HlslInlineExpression(result.Value, result.Kind, [.. inst.DestOperand!.Mask], GetCapturedWidth(inst, result.Scalar));
		return true;
	}

	/// <summary>
	/// The number of components of the expression an instruction's writer captured: one when it is a scalar that the
	/// assignment would broadcast, otherwise one per destination component.
	/// </summary>
	/// <remarks>
	/// <para>
	/// A read of some of the components of a scalar cannot select them with a swizzle (<c>(a * 2.0).yx</c> does not compile),
	/// and a function of a vector computes something else for a scalar (<c>normalize(a * 2.0)</c> is the sign of the
	/// scalar), so <see cref="ReadInline"/> must know which expressions are scalars.
	/// </para>
	/// <para>
	/// This follows how the writers read their sources. The copy, arithmetic, bitwise and comparison writers read an
	/// immediate with equal lanes and an inlined scalar as a scalar, so their expression is a scalar when every value they
	/// read is one; the condition of a conditional move is a scalar when it is written as a test. The other element-wise
	/// writers read each source with all its components. Samples, loads and calls select their result's components.
	/// </para>
	/// </remarks>
	private static int GetCapturedWidth(UsilInstruction inst, bool scalarSelection)
	{
		int width = UsilInlining.GetExpressionWidth(inst);
		if (width == 1 || scalarSelection)
		{
			return 1;
		}
		bool broadcasts;
		switch (inst.InstructionType)
		{
			case UsilInstructionType.Move:
			case UsilInstructionType.MoveConditional:
			case UsilInstructionType.Add:
			case UsilInstructionType.Subtract:
			case UsilInstructionType.Multiply:
			case UsilInstructionType.Divide:
			case UsilInstructionType.Remainder:
			case UsilInstructionType.MultiplyAdd:
			case UsilInstructionType.And:
			case UsilInstructionType.Or:
			case UsilInstructionType.Xor:
			case UsilInstructionType.Not:
			case UsilInstructionType.ShiftLeft:
			case UsilInstructionType.ShiftRight:
			case UsilInstructionType.Minimum:
			case UsilInstructionType.Maximum:
			case UsilInstructionType.Equal:
			case UsilInstructionType.NotEqual:
			case UsilInstructionType.LessThan:
			case UsilInstructionType.LessThanOrEqual:
			case UsilInstructionType.GreaterThan:
			case UsilInstructionType.GreaterThanOrEqual:
				broadcasts = true;
				break;
			case UsilInstructionType.Sample:
			case UsilInstructionType.SampleLODBias:
			case UsilInstructionType.SampleComparison:
			case UsilInstructionType.SampleComparisonLODZero:
			case UsilInstructionType.SampleLOD:
			case UsilInstructionType.SampleDerivative:
			case UsilInstructionType.Gather:
			case UsilInstructionType.GatherComparison:
			case UsilInstructionType.LoadResource:
			case UsilInstructionType.LoadResourceMultisampled:
			case UsilInstructionType.Intrinsic:
				return width;
			default:
				broadcasts = false;
				break;
		}
		for (int i = 0; i < inst.SrcOperands.Count; i++)
		{
			UsilOperand source = inst.SrcOperands[i];
			bool scalar = inst.InstructionType == UsilInstructionType.MoveConditional && i == 0
				? IsInlineTest(source) || IsScalarRead(source, false)
				: IsScalarRead(source, broadcasts);
			if (!scalar)
			{
				return width;
			}
		}
		return 1;
	}

	/// <summary>
	/// Whether <see cref="Read"/> writes the operand as a scalar.
	/// </summary>
	/// <param name="operand">The operand.</param>
	/// <param name="allowScalar">Whether the writer reads it with scalars allowed.</param>
	private static bool IsScalarRead(UsilOperand operand, bool allowScalar)
	{
		if (operand.InlineExpression is { } inline)
		{
			return operand.Mask.Length == 1 || (allowScalar && inline.Width == 1);
		}
		if (operand.IsImmediate)
		{
			int count = operand.OperandType == UsilOperandType.ImmediateInt ? operand.ImmInt.Length : operand.ImmFloat.Length;
			if (count <= 1)
			{
				return true;
			}
			if (!allowScalar)
			{
				return false;
			}
			// Equal bits are written as equal literals, and different bits as different ones.
			int bits = ImmediateBits(operand, 0);
			for (int lane = 1; lane < count; lane++)
			{
				if (ImmediateBits(operand, lane) != bits)
				{
					return false;
				}
			}
			return true;
		}
		return operand.GetValueCount() == 1;
	}

	/// <summary>
	/// Keeps the value of an assignment in capture mode.
	/// </summary>
	/// <returns>Whether capture mode is on, in which case nothing is written.</returns>
	private bool CaptureAssignment(UsilInstruction inst, string value, UsilValueKind kind)
	{
		if (capture is null)
		{
			return false;
		}
		if (capture.Value is not null || inst.DestOperand?.LaneStorage is not null)
		{
			capture.Failed = true;
		}
		else
		{
			capture.Value = value;
			capture.Kind = kind;
		}
		return true;
	}

	/// <summary>
	/// Refuses a line in capture mode, which means the instruction is not one expression.
	/// </summary>
	/// <returns>Whether capture mode is on, in which case the line is not written.</returns>
	private bool CaptureLine()
	{
		if (capture is null)
		{
			return false;
		}
		capture.Failed = true;
		return true;
	}

	/// <summary>
	/// Writes the AND of an inlined comparison with a constant as a selection: <c>a &lt; b ? 1.0 : 0.0</c> instead of
	/// <c>asfloat(((a &lt; b) ? 0xFFFFFFFFu : 0u) &amp; asuint(1.0))</c>.
	/// </summary>
	/// <remarks>
	/// A comparison gives all ones or zero, so its AND with a constant is the constant or zero, bit for bit. This is how
	/// the compiler writes <c>step</c> and conditional constants.
	/// </remarks>
	/// <returns>Whether the instruction was written.</returns>
	private bool TryWriteMaskSelect(UsilInstruction inst)
	{
		for (int side = 0; side < 2; side++)
		{
			UsilOperand mask = inst.SrcOperands[side];
			UsilOperand value = inst.SrcOperands[1 - side];
			if (!value.IsImmediate || value.Negative || value.AbsoluteValue || value.GetValueCount() == 0)
			{
				continue;
			}
			int bits = ImmediateBits(value, 0);
			bool uniform = true;
			for (int lane = 1; lane < value.GetValueCount(); lane++)
			{
				uniform &= ImmediateBits(value, lane) == bits;
			}
			if (!uniform || !IsInlineTest(mask))
			{
				continue;
			}
			string test = ReadInlineTest(mask, true)!;
			uint unsigned = unchecked((uint)bits);
			bool isFloat = unsigned != 0 && unsigned != 0xFFFFFFFF && !DirectX.DirectXProgramToUsil.LooksLikeInteger(unsigned);
			string text = isFloat
				? $"{test} ? {UsilOperand.FormatFloat(BitConverter.Int32BitsToSingle(bits))} : 0.0"
				: $"{test} ? {FormatUIntLiteral(unsigned)} : 0u";
			if (capture is not null)
			{
				capture.Scalar = true;
			}
			Assign(inst, text, isFloat ? UsilValueKind.Float : UsilValueKind.UInt);
			return true;
		}
		return false;
	}

	/// <summary>
	/// Whether the operand is an inlined comparison that <see cref="ReadInlineTest"/> can write as a test.
	/// </summary>
	private static bool IsInlineTest(UsilOperand operand)
	{
		if (operand.InlineExpression is not { } inline)
		{
			return false;
		}
		int writes = inline.Writes;
		bool result = ReadInlineTest(operand, true) is not null;
		inline.Writes = writes;
		return result;
	}

	/// <summary>
	/// The value without the parentheses that enclose all of it, which an assigned value does not need.
	/// </summary>
	private static string WithoutOuterParentheses(string value)
	{
		while (value.Length > 2 && value[0] == '(' && FindClosing(value) == value.Length - 1)
		{
			value = value[1..^1];
		}
		return value;

		static int FindClosing(string text)
		{
			int depth = 0;
			for (int i = 0; i < text.Length; i++)
			{
				if (text[i] is '(' or '[')
				{
					depth++;
				}
				else if (text[i] is ')' or ']')
				{
					depth--;
					if (depth == 0)
					{
						return i;
					}
				}
			}
			return -1;
		}
	}

	/// <summary>
	/// Whether the sign at <paramref name="index"/> belongs to the exponent of a float literal, such as the minus of
	/// <c>6.1035156E-05</c>, so the literal stays one term.
	/// </summary>
	private static bool IsExponentSign(string value, int index)
	{
		return index >= 2 && value[index] is '-' or '+' && value[index - 1] is 'E' or 'e' && char.IsAsciiDigit(value[index - 2]);
	}

	/// <summary>
	/// The addend of a multiply-add with its operator: <c> - x</c> for a negated float addend instead of <c> + -x</c>,
	/// which is the same operation.
	/// </summary>
	private static string Addend(UsilOperand addend, UsilValueKind kind)
	{
		if (kind == UsilValueKind.Float && !addend.AbsoluteValue)
		{
			if (addend.Negative && addend.OperandType != UsilOperandType.Multiple)
			{
				UsilOperand positive = new(addend);
				positive.Negative = false;
				return $" - {Parenthesize(Read(positive, kind, true))}";
			}
			if (addend.OperandType == UsilOperandType.ImmediateFloat && !addend.Negative && addend.ImmFloat.Length > 0
				&& addend.ImmFloat.All(v => float.IsFinite(v) && v < 0f))
			{
				UsilOperand positive = new(addend);
				positive.ImmFloat = [.. addend.ImmFloat.Select(v => -v)];
				return $" - {Read(positive, kind, true)}";
			}
		}
		return $" + {Read(addend, kind, true)}";
	}

	/// <summary>
	/// Reads an inlined expression for <paramref name="operand"/>: the components it selects, as <paramref name="kind"/>,
	/// in parentheses unless it is a primary, unary or multiplicative expression.
	/// </summary>
	private static string ReadInline(UsilOperand operand, HlslInlineExpression inline, UsilValueKind kind, bool allowScalar)
	{
		inline.Writes++;
		int count = operand.Mask.Length;
		string swizzle;
		if (inline.Width == 1)
		{
			// A scalar broadcast to every written component: any of them is the scalar.
			if (operand.Mask.Any(c => !inline.Components.Contains(c)))
			{
				inline.Invalid = true;
			}
			swizzle = count == 1 || allowScalar ? string.Empty : $".{new string('x', count)}";
		}
		else
		{
			int[] positions = [.. operand.Mask.Select(c => Array.IndexOf(inline.Components, c))];
			if (positions.Any(p => p < 0 || p > 3))
			{
				inline.Invalid = true;
				positions = [.. positions.Select(p => Math.Clamp(p, 0, 3))];
			}
			bool identity = count == inline.Width && positions.Select((p, i) => p == i).All(b => b);
			swizzle = identity ? string.Empty : $".{string.Concat(positions.Select(p => UsilConstants.MaskChars[p]))}";
		}
		string value = swizzle.Length == 0 ? inline.Text : $"{AsPrimary(inline.Text)}{swizzle}";
		string converted = Convert(value, inline.Kind, kind, count);
		if (!string.Equals(converted, value, StringComparison.Ordinal))
		{
			return converted;
		}
		return GetPrecedence(value) >= AdditivePrecedence ? $"({value})" : value;
	}

	/// <summary>
	/// Reads the left operand of a sum or difference: an inlined sum there needs no parentheses, because <c>a + b + c</c>
	/// adds <c>a + b</c> first.
	/// </summary>
	private static string ReadLeftOfSum(UsilOperand operand, UsilValueKind kind)
	{
		string value = Read(operand, kind, true);
		if (operand.InlineExpression is null || operand.Negative || operand.AbsoluteValue || !value.StartsWith('('))
		{
			return value;
		}
		string inner = WithoutOuterParentheses(value);
		return inner.Length == value.Length - 2 && GetPrecedence(inner) == AdditivePrecedence ? inner : value;
	}

	/// <summary>
	/// The test of an inlined comparison read as a condition, such as <c>a &lt; b</c> for the mask of <c>a &lt; b</c>, or null
	/// when the operand is not one whole comparison.
	/// </summary>
	/// <remarks>
	/// A scalar comparison read in several lanes is the same test for each, which a conditional move with a scalar
	/// condition applies to every lane.
	/// </remarks>
	private static string? ReadInlineTest(UsilOperand operand, bool nonZero)
	{
		if (operand.InlineExpression is not { } inline || operand.Negative || operand.AbsoluteValue || operand.Mask.Length == 0
			|| operand.Mask.Any(c => c != operand.Mask[0])
			|| inline.Kind != UsilValueKind.UInt || inline.Width != 1 || !inline.Components.Contains(operand.Mask[0])
			|| !inline.Text.StartsWith('(') || !inline.Text.EndsWith(MaskSuffix, StringComparison.Ordinal))
		{
			return null;
		}
		string test = inline.Text[1..^MaskSuffix.Length];
		if (!IsBalanced(test))
		{
			return null;
		}
		inline.Writes++;
		return nonZero ? test : $"!({test})";
	}

	/// <summary>
	/// The expression as a primary expression that a swizzle can follow.
	/// </summary>
	private static string AsPrimary(string text)
	{
		return GetPrecedence(text) == PrimaryPrecedence && !LiteralPattern().IsMatch(text) ? text : $"({text})";
	}

	private const int PrimaryPrecedence = 0;
	private const int UnaryPrecedence = 1;
	private const int AdditivePrecedence = 3;

	/// <summary>
	/// The precedence class of the operator an expression ends with at its top level: 0 for a primary expression (a
	/// name, call, literal or parenthesized expression, with member accesses), 1 for a unary one, 2 multiplicative,
	/// 3 additive and higher for shifts, comparisons, bit operators, logical operators and the conditional.
	/// </summary>
	private static int GetPrecedence(string text)
	{
		int depth = 0;
		int result = PrimaryPrecedence;
		for (int i = 0; i < text.Length; i++)
		{
			char c = text[i];
			if (c is '(' or '[')
			{
				depth++;
			}
			else if (c is ')' or ']')
			{
				depth--;
			}
			else if (depth == 0 && c == ' ')
			{
				int end = text.IndexOf(' ', i + 1);
				if (end < 0)
				{
					continue;
				}
				int precedence = text[(i + 1)..end] switch
				{
					"*" or "/" or "%" => 2,
					"+" or "-" => 3,
					"<<" or ">>" => 4,
					"<" or ">" or "<=" or ">=" => 5,
					"==" or "!=" => 6,
					"&" => 7,
					"^" => 8,
					"|" => 9,
					"&&" => 10,
					"||" => 11,
					"?" or ":" => 12,
					_ => PrimaryPrecedence,
				};
				result = Math.Max(result, precedence);
			}
		}
		if (result == PrimaryPrecedence && text.Length > 0 && text[0] is '-' or '~' or '!')
		{
			return UnaryPrecedence;
		}
		return result;
	}

	private static bool IsBalanced(string text)
	{
		int depth = 0;
		foreach (char c in text)
		{
			if (c is '(' or '[')
			{
				depth++;
			}
			else if (c is ')' or ']')
			{
				depth--;
				if (depth < 0)
				{
					return false;
				}
			}
		}
		return depth == 0;
	}

	/// <summary>
	/// Removes the declarations of temporary register variables the function no longer reads or writes, because every
	/// value they held was inlined.
	/// </summary>
	private string RemoveUnusedTemporaries(string text)
	{
		foreach (UsilLocal local in program.Locals)
		{
			if (local.IsArray || local.UsilType != UsilLocalType.Vector4 || !TemporaryNamePattern().IsMatch(local.Name))
			{
				continue;
			}
			string declaration = $"\t{local.Type} {local.Name};\n";
			int position = text.IndexOf(declaration, StringComparison.Ordinal);
			if (position < 0 || text.IndexOf(declaration, position + 1, StringComparison.Ordinal) >= 0)
			{
				continue;
			}
			Regex usage = new($@"\b{Regex.Escape(local.Name)}\b", RegexOptions.CultureInvariant);
			if (usage.Matches(text).Count != 1)
			{
				continue;
			}
			int lineStart = text.LastIndexOf('\n', position) + 1;
			if (text.AsSpan(lineStart, position + 1 - lineStart).Trim('\t').Length != 0)
			{
				continue;
			}
			text = string.Concat(text.AsSpan(0, lineStart), text.AsSpan(position + declaration.Length));
		}
		return text;
	}

	[GeneratedRegex(@"^i?tmp\d+$", RegexOptions.CultureInvariant)]
	private static partial Regex TemporaryNamePattern();

	[GeneratedRegex(@"^-?[0-9]", RegexOptions.CultureInvariant)]
	private static partial Regex LiteralPattern();
}
