using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using AssetRipper.Primitives;
using Iced.Intel;
using System.Collections.Immutable;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Runtime;

/// <summary>
/// Everything that is found out about a <see cref="HandmadeImage"/>, in the order in which a game is read.
/// </summary>
internal sealed class HandmadeRuntime
{
	public CodeRunReader Code { get; }

	public NoReturnAnalysis Returns { get; }

	public NativeTracer Tracer { get; }

	public RuntimeFunctions Functions { get; }

	public GeneratedCodeCensus Census { get; }

	public ImmutableArray<(RuntimeOffset Offset, int Value)> FoundOffsets { get; }

	public RuntimeLayout Layout { get; }

	public ExceptionNames Exceptions { get; }

	public RuntimeHelpers Helpers { get; }

	/// <param name="image">The image, to which nothing is added afterwards.</param>
	/// <param name="version">The version of Unity that decides about the expected offsets.</param>
	public HandmadeRuntime(HandmadeImage image, UnityVersion version)
	{
		Code = new CodeRunReader(image);
		Returns = new NoReturnAnalysis(Code, image, image, image.Managed.Contains);
		Tracer = new NativeTracer(Code, image, Returns, image.Platform);
		Functions = new RuntimeFunctions(Code, image, Tracer, image.Managed.Contains);
		Census = GeneratedCodeCensus.Take(image, image, [.. image.Managed.Order()], a => image.MethodInfos.TryGetValue(a, out NativeRegister register) ? register : null);
		ForwardedRoles forwarded = new(Tracer, Functions);
		RuntimeLayoutProbe probe = new(image, Tracer, image, Functions, Census, a => forwarded.Find(a) is HelperRole.InitializeClass, a => a is { Offset: 8, Size: 4 });
		FoundOffsets = probe.Find();
		Layout = new RuntimeLayout(RuntimeLayoutTable.Get(version), FoundOffsets);
		Exceptions = new ExceptionNames(image, image, Tracer, Returns, Functions, image.Managed.Contains);
		Helpers = new RuntimeHelpers(Code, image, Tracer, Returns, Functions, Exceptions, Census, Layout, image.Managed.Contains, image.ListPosition);
	}

	public HandmadeRuntime(HandmadeImage image)
		: this(image, new UnityVersion(2022, 3))
	{
	}
}
