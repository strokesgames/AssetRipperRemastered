using AssetRipper.Export.Tests.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3;

/// <summary>
/// What is known about the builds of the sample scripts, which have one small method for each kind of code and nothing else.
/// </summary>
/// <remarks>
/// Their namespace is <see cref="Namespace"/>. The other builds have the scripts of a small game.
/// </remarks>
internal static class SampleScripts
{
	/// <summary>
	/// The namespace of the sample scripts.
	/// </summary>
	public const string Namespace = "Truth";

	private const string CallThatReturnsItsObject = "it reads a structure through a method that returns the structure as it is";
	private const string MissingValueIsNull = "a Nullable equals null exactly if it has no value";
	private const string FieldThroughProperty = "the code of a getter is in the caller, and the private field in it has a property of its own";
	private const string DisposeInHandler = "Clang has put the code of Dispose into the handler that calls it";
	private const string SharedCode = "the binary has one copy of two methods with the same code, and only the other one can be named here";

	/// <summary>
	/// The number of recovered methods of each build, by <see cref="ReviewedBody.GetBuildName"/>. It may only grow.
	/// </summary>
	public static Dictionary<string, int> ExpectedCounts { get; } = new(StringComparer.Ordinal)
	{
		["2022.3.62f3 Windows"] = 2798,
		["2022.3.62f3"] = 2738,
		["2022.3.62f3 ARM64"] = 2725,
		["6000.0.79f1"] = 2682,
		["6000.0.79f1 ARM64"] = 2659,
	};

	/// <summary>
	/// The bodies that are right although the comparison calls them different, each with the reason. All of them also run in
	/// <see cref="ExecutionValidation"/>.
	/// </summary>
	public static Dictionary<string, string> KnownDifferences { get; } = new(StringComparer.Ordinal)
	{
		["System.Boolean Truth.Casts::HasWrite()"] = "Enum.HasFlag becomes a comparison of bits",
		["System.Void Truth.Divisions::DivisionUnused(System.Int32, System.Int32)"] = "the native compiler removes a division whose result nobody uses, and its exception with it",
		["Truth.Casts+Square Truth.Edges::CastThenUse(Truth.Casts+Shape)"] = "IL2CPP checks the type where the result is used, which is after a call here",
		["System.Void Truth.Aliases::ViaMeter(Truth.Meter&)"] = CallThatReturnsItsObject,
		["System.Boolean Truth.Meter::Equals(System.Object)"] = CallThatReturnsItsObject,
		["System.Boolean Truth.Structures::CallEquals()"] = CallThatReturnsItsObject,
		["System.Int32 Truth.Nullables::MeterValue()"] = MissingValueIsNull,
		["System.Int64 Truth.Nullables::WideOrThrow()"] = MissingValueIsNull,
		["System.Single Truth.TruthBehaviour::ScreenWidth()"] = "the sum of position and width is what xMax returns",
		["System.Int32 Truth.FoldedCalls::GetWorth()"] = FieldThroughProperty,
		["System.Int32 Truth.FoldedCalls::GetWorthTwice()"] = FieldThroughProperty,
		["System.Boolean Truth.FoldedCalls::WorthInCondition(System.Int32)"] = FieldThroughProperty,
		["System.Int32 Truth.FoldedCalls::UsePeek(System.Int32)"] = SharedCode,
		["System.Int32 Truth.FoldedCalls::UsePeekTwice(System.Int32)"] = SharedCode,
		["System.Void Truth.FoldedCalls::UsePlace(System.Int32)"] = SharedCode,
		["System.Int32 Truth.FoldedCalls::UseMix(System.Int32)"] = SharedCode,
		["System.Int32 Truth.FoldedCalls::UseStepUp(System.Int32)"] = SharedCode,
		["System.Int32 Truth.FoldedCalls::PeekInLoop(System.Int32)"] = SharedCode,
		["System.Int32 Truth.FoldedCalls::NewAndUse(System.Int32)"] = SharedCode,
		["System.Int32 Truth.Vault::CallsOpen(System.Int32)"] = SharedCode,
		["System.Boolean Truth.TruthCoroutines+<LambdaInLoop>d__29::MoveNext()"] = "the source has no statement that forgets the object with the variables, so the finished body has none either",
		["System.Boolean Truth.Yields+<WithFinally>d__14::MoveNext()"] = DisposeInHandler,
		["System.Boolean Truth.Yields+<OfType>d__29`1::MoveNext()"] = DisposeInHandler,
		["System.Boolean Truth.Yields+<OverAny>d__9::MoveNext()"] = DisposeInHandler,
		["System.Boolean Truth.Yields+<Tree>d__20::MoveNext()"] = DisposeInHandler,
	};

	/// <summary>
	/// The bodies whose printed source is right although the comparison calls it different from them, each with the reason.
	/// </summary>
	public static Dictionary<string, string> KnownSourceDifferences { get; } = new(StringComparer.Ordinal)
	{
		["System.String Truth.FastWorker::get_Label()"] = "the compiler joins two constant strings",
		["System.String Corpus.Effects::DescribeAll()"] = "Clang has made two copies of the end, so the source has the lambda expression twice and the compiler makes two methods of it",
	};

	/// <summary>
	/// The methods whose exception handler does not help, with the reason why they are stubs.
	/// </summary>
	/// <remarks>
	/// Clang assumes that divisions never fail and removes the handler, and on Windows a division that fails ends the program without asking
	/// the handler. So the division itself stops the method. Nothing can fail in an empty block either. Those methods have no reason, because
	/// their bodies are recovered.
	/// </remarks>
	public static Dictionary<string, StubReason?> MethodsWithRemovedHandlers { get; } = new(StringComparer.Ordinal)
	{
		["Corpus.Core.MathUtil::SafeDivide"] = StubReason.UnprovenDivision,
		["Truth.Handlers::DivideSafely"] = StubReason.UnprovenDivision,
		["Truth.Handlers+<IteratorWithFinally>d__29::System.IDisposable.Dispose"] = null,
		["Truth.Yields+<WithUsing>d__13::System.IDisposable.Dispose"] = null,
		["Truth.Yields+<WithFinally>d__14::System.IDisposable.Dispose"] = null,
		["Truth.Yields+<FinallyAndBreak>d__15::System.IDisposable.Dispose"] = null,
	};
}
