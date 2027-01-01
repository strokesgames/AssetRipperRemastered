using AssetRipper.Assets;
using AssetRipper.Assets.Metadata;
using AssetRipper.Primitives;
using AssetRipper.SourceGenerated;
using AssetRipper.SourceGenerated.Classes.ClassID_1931382934;
using AssetRipper.SourceGenerated.Classes.ClassID_199;
using AssetRipper.SourceGenerated.Classes.ClassID_212;
using AssetRipper.SourceGenerated.Classes.ClassID_23;
using AssetRipper.SourceGenerated.Classes.ClassID_25;
using AssetRipper.SourceGenerated.Extensions;
using System.Buffers.Binary;

namespace AssetRipper.Import.Tests.AssetCreation;

/// <summary>
/// Renderers of Unity 7 players, which have a mesh LOD for global illumination between the known fields.
/// </summary>
/// <remarks>
/// The data is from a Windows player of a test project, built with Unity 7000.0.0a23.
/// </remarks>
internal class Unity7RendererLayoutTests
{
	/// <summary>
	/// The part before the added field is the same size in all three renderers, because each has one material.
	/// </summary>
	private const int AddedFieldOffset = 136;

	private const string MeshRenderer = """
		00000000020000000000000001010101000101010200000101000000ffff0000000000000100000000000000ffffffff0000803f0000803f0000000000000000
		0000803f0000803f0000000000000000010000000200000004000000000000000000000000000000000000000000000000000000000000000000000000000000
		000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000
		""";

	/// <summary>
	/// A white sprite of 0.48 by 0.48 units, which is object 15 of the second file the scene depends on.
	/// </summary>
	private const string SpriteRenderer = """
		00000000030000000000000001000001000100010000000101000000ffff0000000000000100000000000000ffffffff0000803f0000803f0000000000000000
		0000803f0000803f0000000000000000010000000100000002000000000000000000000000000000000000000000000000000000000000000000000000000000
		000000000000000000000000000000000000000000000000020000000f000000000000000000803f0000803f0000803f0000803f00000000000000008fc2f53e
		8fc2f53e0000003f00000000010000000000000000000000
		""";

	private const string ParticleSystemRenderer = """
		00000000010000000000000001000001000100000000000101000000ffff0000000000000100000000000000ffffffff0000803f0000803f0000000000000000
		0000803f0000803f0000000000000000010000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000
		00000000000000000000000000000000000000000000000000000000000000000000003f000000000000000000000040000000000000803f0000000000000000
		00000000000000000000000000000000000000000000000001010100010000000000000004000000000103040000000004000000000103040000000000000000
		000000000000000000000000000000000000000000000000000000000000000000000000000000000000803f0000803f0000803f0000803f
		""";

	private static readonly UnityVersion Unity7 = UnityVersion.Parse("7000.0.0a23");

	[Test]
	public async Task SpriteRendererKeepsItsSpriteAndColor()
	{
		await AssertHasSprite(Unity7AssetReader.Read(ClassIDType.SpriteRenderer, Unity7, GetData(SpriteRenderer)));
	}

	[Test]
	public async Task RendererKeepsItsSortingOrder()
	{
		byte[] data = GetData(MeshRenderer);
		BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(AddedFieldOffset), 7);
		BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(AddedFieldOffset + 4), 0x12345678);
		BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(AddedFieldOffset + 8), 3);
		BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(AddedFieldOffset + 10), 11);

		IUnityObjectBase asset = Unity7AssetReader.Read(ClassIDType.MeshRenderer, Unity7, data);

		await Assert.That(asset).IsAssignableTo<IMeshRenderer>();
		IMeshRenderer renderer = (IMeshRenderer)asset;
		using (Assert.Multiple())
		{
			await Assert.That(renderer.SortingLayerID_Int32).IsEqualTo(0x12345678);
			await Assert.That(renderer.SortingLayer).IsEqualTo((short)3);
			await Assert.That(renderer.SortingOrder).IsEqualTo((short)11);
			await Assert.That(renderer.MaskInteraction).IsEqualTo(0);
		}
	}

	[Test]
	public async Task ParticleSystemRendererIsReadable()
	{
		IUnityObjectBase asset = Unity7AssetReader.Read(ClassIDType.ParticleSystemRenderer, Unity7, GetData(ParticleSystemRenderer));

		await Assert.That(asset).IsAssignableTo<IParticleSystemRenderer>();
		IParticleSystemRenderer renderer = (IParticleSystemRenderer)asset;
		using (Assert.Multiple())
		{
			await Assert.That(renderer.MaxParticleSize).IsEqualTo(0.5f);
			await Assert.That(renderer.LengthScale).IsEqualTo(2f);
			await Assert.That(renderer.MeshWeighting3).IsEqualTo(1f);
		}
	}

	/// <summary>
	/// Unity 7 releases from before the field was added, and earlier versions.
	/// </summary>
	[Test]
	[Arguments("7000.0.0a13")]
	[Arguments("6000.7.0a4")]
	public async Task RendererWithoutTheFieldIsReadAsBefore(string version)
	{
		byte[] data = GetData(SpriteRenderer);

		await AssertHasSprite(Unity7AssetReader.Read(ClassIDType.SpriteRenderer, UnityVersion.Parse(version), [.. data[..AddedFieldOffset], .. data[(AddedFieldOffset + 4)..]]));
	}

	/// <summary>
	/// The classes that have the added field in the type trees of 7000.0.0a23. The layout is chosen by the interface.
	/// </summary>
	[Test]
	[Arguments(23, "MeshRenderer")]
	[Arguments(96, "TrailRenderer")]
	[Arguments(120, "LineRenderer")]
	[Arguments(137, "SkinnedMeshRenderer")]
	[Arguments(199, "ParticleSystemRenderer")]
	[Arguments(212, "SpriteRenderer")]
	[Arguments(227, "BillboardRenderer")]
	[Arguments(331, "SpriteMask")]
	[Arguments(73398921, "VFXRenderer")]
	[Arguments(483693784, "TilemapRenderer")]
	[Arguments(1120581460, "RenderAs2D")]
	[Arguments(1931382933, "UIRenderer")]
	[Arguments(1931382934, "PanelRenderer")]
	[Arguments(1971053207, "SpriteShapeRenderer")]
	public async Task ClassWithTheAddedFieldIsARenderer(int classID, string name)
	{
		IUnityObjectBase? asset = AssetFactory.CreateSerialized(new AssetInfo(AssetCreator.CreateCollection(Unity7), 1, classID), Unity7);

		await Assert.That(asset is IRenderer or IPanelRenderer).IsTrue().Because($"{name} would be read 4 bytes off");
	}

	private static async Task AssertHasSprite(IUnityObjectBase asset)
	{
		await Assert.That(asset).IsAssignableTo<ISpriteRenderer>();
		ISpriteRenderer renderer = (ISpriteRenderer)asset;
		using (Assert.Multiple())
		{
			await Assert.That((renderer.Sprite!.FileID, renderer.Sprite.PathID)).IsEqualTo((2, 15L));
			await Assert.That((renderer.Color.R, renderer.Color.G, renderer.Color.B, renderer.Color.A)).IsEqualTo((1f, 1f, 1f, 1f));
			await Assert.That((renderer.Size!.X, renderer.Size.Y)).IsEqualTo((0.48f, 0.48f));
			await Assert.That(renderer.AdaptiveModeThreshold).IsEqualTo(0.5f);
			await Assert.That(renderer.WasSpriteAssigned).IsTrue();
		}
	}

	private static byte[] GetData(string hex)
	{
		return Convert.FromHexString(string.Concat(hex.Where(char.IsAsciiHexDigit)));
	}
}
