namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

/// <summary>
/// The texts of <see cref="StubReason"/> for the export report.
/// </summary>
internal static class StubReasons
{
	/// <summary>
	/// Whether a method was given up because of <see cref="EngineLimits"/>.
	/// </summary>
	public static bool IsLimit(StubReason reason)
	{
		return reason is StubReason.CodeSizeLimit or StubReason.TermLimit or StubReason.TermDepthLimit or StubReason.PassLimit or StubReason.WorkLimit;
	}

	/// <summary>
	/// The text of a reason: one stable, lowercase phrase without the details of a method, so that the report can count it.
	/// </summary>
	public static string GetText(StubReason reason)
	{
		return reason switch
		{
			StubReason.NoNativeCode => "no native code",
			StubReason.UnsupportedArchitecture => "not x86-64 code",
			StubReason.GenericCode => "generic code",
			StubReason.ExceptionHandler => "exception handler",
			StubReason.UnknownUnwindInformation => "unknown unwind information",
			StubReason.CodeSizeLimit => "method too large",
			StubReason.TermLimit => "too many values",
			StubReason.TermDepthLimit => "value nested too deeply",
			StubReason.PassLimit => "too many lifting passes",
			StubReason.WorkLimit => "too much work",
			StubReason.UndecodableCode => "undecodable code",
			StubReason.JumpOutOfMethod => "jump out of the method",
			StubReason.UnsupportedInstruction => "unsupported instruction",
			StubReason.ControlFlow => "unsupported control flow",
			StubReason.Loop => "unsupported loop",
			StubReason.JumpTable => "unproven jump table",
			StubReason.UndefinedValue => "undefined value",
			StubReason.StackAddressEscapes => "stack address escapes",
			StubReason.MemoryBarrier => "memory barrier",
			StubReason.UnprovenDivision => "division by a value that may be zero",
			StubReason.ReferenceUsedAsInteger => "reference used as an integer",
			StubReason.RuntimeLayout => "unproven runtime layout",
			StubReason.UnknownNativeFunction => "call to an unknown native function",
			StubReason.UnresolvedMetadata => "unresolved metadata",
			StubReason.UntypedMemory => "access to untyped memory",
			StubReason.UnknownTypeLayout => "unknown type layout",
			StubReason.UnknownField => "unknown field",
			StubReason.PartialFieldStore => "partial field store",
			StubReason.StructValue => "structure passed by value",
			StubReason.ByReference => "by-reference value",
			StubReason.UnsafeCode => "unsafe code",
			StubReason.VirtualCall => "virtual call",
			StubReason.ArrayAccess => "array access",
			StubReason.TypeTest => "cast or type test",
			StubReason.Boxing => "boxing",
			StubReason.Throw => "throw statement",
			StubReason.AmbiguousCallee => "ambiguous callee",
			StubReason.CalleeKnownOnlyByAccessibility => "callee known only by accessibility",
			StubReason.NoMatchingCallee => "no matching callee",
			StubReason.DirectCallToOverridableMethod => "direct call to an overridable method",
			StubReason.NullCheckWithoutSource => "null check without a source",
			StubReason.ClassInitializationWithoutSource => "class initialization without a source",
			StubReason.ConstructorChain => "unsupported constructor chain",
			StubReason.InaccessibleMember => "inaccessible member",
			StubReason.CompilerGeneratedMember => "compiler-generated member",
			StubReason.NotExpressible => "not expressible in IL",
			StubReason.InvalidBody => "invalid generated body",
			StubReason.ProofFailed => "proof failed",
			StubReason.InternalError => "internal error",
			_ => throw new ArgumentOutOfRangeException(nameof(reason), reason, null),
		};
	}
}
