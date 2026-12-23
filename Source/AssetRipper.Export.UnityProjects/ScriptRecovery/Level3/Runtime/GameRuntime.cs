using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using Cpp2IL.Core.Model.Contexts;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// Everything that the engine knows about one game before it looks at a method.
/// </summary>
/// <remarks>
/// There is one per game. All parts are safe to share between threads, and what they say does not depend on the order in which they
/// are asked.
/// </remarks>
internal sealed class GameRuntime
{
	/// <summary>
	/// The types and members of the game.
	/// </summary>
	public ManagedModel Model { get; }

	/// <inheritdoc cref="INativeImage"/>
	public INativeImage Image { get; }

	/// <inheritdoc cref="IGameMethods"/>
	public IGameMethods Methods { get; }

	/// <inheritdoc cref="IMetadataSlots"/>
	public IMetadataSlots MetadataSlots { get; }

	/// <inheritdoc cref="IGenericContexts"/>
	public IGenericContexts GenericContexts { get; }

	/// <inheritdoc cref="IRuntimeLayout"/>
	public IRuntimeLayout Layout { get; }

	/// <inheritdoc cref="IRuntimeHelpers"/>
	public IRuntimeHelpers Helpers { get; }

	/// <inheritdoc cref="ITypeLayout"/>
	public ITypeLayout TypeLayout { get; }

	/// <inheritdoc cref="ICallingConvention"/>
	public ICallingConvention CallingConvention { get; }

	/// <inheritdoc cref="DefaultClasses"/>
	public DefaultClasses Defaults { get; }

	/// <inheritdoc cref="EngineCallNames"/>
	public EngineCallNames EngineCalls { get; }

	/// <summary>
	/// The offsets that the code of the game shows, whether or not they are the expected ones.
	/// </summary>
	public ImmutableArray<(RuntimeOffset Offset, int Value)> FoundOffsets { get; }

	private GameRuntime(ApplicationAnalysisContext context, NativeImage image)
	{
		Image = image;
		GameMetadata metadata = new(context);
		GameMethods methods = new(metadata);
		IMetadataUsages usages = context.MetadataVersion >= 27 ? new EncodedMetadataUsages(image, context.MetadataVersion) : new ListedMetadataUsages(context);
		Model = metadata.Model;
		Methods = methods;
		MetadataSlots slots = new(metadata, usages);
		MetadataSlots = slots;
		GenericContexts = new GenericContexts(metadata);
		TypeLayout = new TypeLayout(Model, new GameFieldTables(metadata), image.Platform is not NativePlatform.Windows);
		CallingConvention = image.Platform switch
		{
			NativePlatform.Windows => new WindowsCallingConvention(TypeLayout, methods.UsesFullySharedCode),
			NativePlatform.SystemV => new SystemVCallingConvention(Model, TypeLayout, methods.UsesFullySharedCode),
			_ => new Arm64CallingConvention(Model, TypeLayout, methods.UsesFullySharedCode),
		};
		EngineCalls = new EngineCallNames(Model, metadata.IsInternalCall);

		CodeRunReader code = new(image);
		ICatchTable catches = image.Platform is NativePlatform.Windows ? new WindowsCatchTable(image) : new ElfCatchTable(image);
		NoReturnAnalysis returns = new(code, image, catches, methods.IsManaged);
		NativeTracer tracer = new(code, image, returns, image.Platform);
		RuntimeFunctions functions = new(code, image, tracer, methods.IsManaged);
		GeneratedCodeCensus census = GeneratedCodeCensus.Take(image, usages, methods.Addresses, a => FindMethodInfo(methods, a));
		ForwardedRoles forwarded = new(tracer, functions);
		RuntimeLayoutProbe probe = new(image, tracer, catches, functions, census, a => forwarded.Find(a) is HelperRole.InitializeClass, a => IsStaticField(slots, a));
		FoundOffsets = probe.Find();
		Layout = new RuntimeLayout(RuntimeLayoutTable.Get(context.UnityVersion), FoundOffsets);
		ExceptionNames exceptions = new(image, catches, tracer, returns, functions, methods.IsManaged);
		Helpers = new RuntimeHelpers(code, image, tracer, returns, functions, exceptions, census, Layout, methods.IsManaged, usages.ListPosition,
			new NativeThrows(code, image, tracer, returns, new ExceptionWrappers(image), methods.IsManaged), new MathLibrary(image));
		Defaults = DefaultClasses.Find(context.UnityVersion, image, tracer, Model);
	}

	/// <summary>
	/// Reads a game, or returns null if its binary is not x86-64 code for Windows, Linux or Android, or ARM64 code for Android.
	/// </summary>
	/// <param name="context">The game, for which an output format has already built the assemblies.</param>
	/// <exception cref="InvalidDataException">The binary is damaged.</exception>
	public static GameRuntime? Create(ApplicationAnalysisContext context)
	{
		ImageContent content = () => context.Binary.GetRawBinaryContent();
		NativeImage? image = PortableExecutableReader.Read(content) ?? ElfReader.Read(content);
		return image is null ? null : new GameRuntime(context, image);
	}

	/// <summary>
	/// The register in which the shared code at an address gets its <c>MethodInfo</c>, or null if there is other code or it is not certain.
	/// </summary>
	private NativeRegister? FindMethodInfo(GameMethods methods, ulong address)
	{
		if (!methods.HasOnlyInstances(address))
		{
			return null;
		}
		try
		{
			NativeLocation[] places = [.. methods.GetOwners(address).Select(o => CallingConvention.GetPlacement(o).MethodInfo).Distinct()];
			return places is [{ IsOnStack: false } place] ? place.Register : null;
		}
		catch (StubException)
		{
			return null;
		}
	}

	/// <summary>
	/// Whether an access through a class has the offset and the size of one of its static fields.
	/// </summary>
	private bool IsStaticField(MetadataSlots slots, StaticAccess access)
	{
		return slots.FindClass(access.Slot) is { } type
			&& TypeLayout.FindStaticLeaves(type, access.Offset, access.Size) is [LayoutLeaf leaf]
			&& leaf.Offset == access.Offset
			&& leaf.Size == access.Size;
	}
}
