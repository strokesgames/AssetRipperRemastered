using AssetRipper.Assets.Collections;
using AssetRipper.Export.Modules.Models.Viewing;
using AssetRipper.Primitives;
using AssetRipper.SourceGenerated.Classes.ClassID_1;
using AssetRipper.SourceGenerated.Classes.ClassID_25;
using AssetRipper.SourceGenerated.Extensions;
using System.Buffers;
using System.Buffers.Binary;
using System.Text;

namespace AssetRipper.Export.Tests.Models.Viewing;

/// <summary>
/// The container that the browser reads. The numbers here are written by hand, because they are the border to the scripts.
/// </summary>
internal class ViewerFormatTests
{
	[Test]
	public async Task AnswerStartsWithItsNameAndVersion()
	{
		ArrayBufferWriter<byte> output = new();

		ViewerFormat.WriteStart(output);

		await Assert.That(Convert.ToHexString(output.WrittenSpan)).IsEqualTo("4152535601000000").Because("ARSV and version 1");
	}

	[Test]
	[Arguments(0, 8)]
	[Arguments(1, 16)]
	[Arguments(7, 16)]
	[Arguments(8, 16)]
	[Arguments(9, 24)]
	public async Task SectionsFillUpToAMultipleOfEight(int length, int expectedSize)
	{
		byte[] payload = Enumerable.Repeat((byte)0xFF, length).ToArray();
		ArrayBufferWriter<byte> output = new();
		output.GetSpan(100).Fill(0xEE);

		ViewerFormat.WriteSection(output, ViewerSection.Mesh, payload);

		byte[] written = output.WrittenSpan.ToArray();
		using (Assert.Multiple())
		{
			await Assert.That(written.Length).IsEqualTo(expectedSize);
			await Assert.That(BinaryPrimitives.ReadInt32LittleEndian(written)).IsEqualTo(20);
			await Assert.That(BinaryPrimitives.ReadInt32LittleEndian(written.AsSpan(4))).IsEqualTo(length).Because("the length is without the padding");
			await Assert.That(written.AsSpan(8, length).SequenceEqual(payload)).IsTrue();
			await Assert.That(written.Skip(8 + length).All(value => value == 0)).IsTrue();
		}
	}

	[Test]
	public async Task SectionInTwoStepsIsTheSame()
	{
		byte[] payload = [1, 2, 3, 4, 5];
		ArrayBufferWriter<byte> steps = new();
		ArrayBufferWriter<byte> whole = new();

		ViewerFormat.WriteSection(steps, ViewerSection.Texture, payload.Length);
		steps.Write(payload);
		ViewerFormat.WritePadding(steps, payload.Length);
		ViewerFormat.WriteSection(whole, ViewerSection.Texture, payload);

		await Assert.That(steps.WrittenSpan.SequenceEqual(whole.WrittenSpan)).IsTrue();
	}

	[Test]
	public async Task ProblemHasTheNumberAndTheReason()
	{
		ArrayBufferWriter<byte> output = new();

		ViewerFormat.WriteProblem(output, ViewerSection.TextureProblem, 7, "zu groß");

		byte[] written = output.WrittenSpan.ToArray();
		int length = BinaryPrimitives.ReadInt32LittleEndian(written.AsSpan(4));
		using (Assert.Multiple())
		{
			await Assert.That(BinaryPrimitives.ReadInt32LittleEndian(written)).IsEqualTo(31);
			await Assert.That(BinaryPrimitives.ReadInt32LittleEndian(written.AsSpan(8))).IsEqualTo(7);
			await Assert.That(Encoding.UTF8.GetString(written, 12, length - 4)).IsEqualTo("zu groß");
			await Assert.That(written.Length % 8).IsEqualTo(0);
		}
	}

	[Test]
	[Arguments(float.NaN, 0f)]
	[Arguments(float.PositiveInfinity, float.MaxValue)]
	[Arguments(float.NegativeInfinity, float.MinValue)]
	[Arguments(-1.5f, -1.5f)]
	public async Task NumbersBecomeFinite(float value, float expected)
	{
		await Assert.That(ViewerFormat.Finite(value)).IsEqualTo(expected);
	}

	[Test]
	public async Task NumbersOfTheSectionsAreFixed()
	{
		string numbers = string.Join(' ', Enum.GetValues<ViewerSection>().Select(kind => $"{kind}={(int)kind}"));

		await Assert.That(numbers).IsEqualTo("Header=1 Parents=2 Flags=3 NameOffsets=4 Names=5 Worlds=6 Instances=7 InstanceLightmaps=8 InstanceColors=9 ClassOffsets=10 Classes=11 InstanceFlags=12 Mesh=20 MeshProblem=21 Texture=30 TextureProblem=31");
	}

	[Test]
	public async Task SceneFindsTheNumberOfAnObject()
	{
		ProcessedAssetCollection collection = AssetCreator.CreateCollection(UnityVersion.V_2022);
		IGameObject first = collection.CreateGameObject();
		IGameObject second = collection.CreateGameObject();
		IGameObject stranger = collection.CreateGameObject();
		ViewerScene scene = new()
		{
			Name = "Level",
			Token = ViewerScene.CreateToken(),
			Objects = [first, second],
			Parents = [-1, 0],
			Meshes = [],
			Textures = [],
			Chunks = [],
			Description = [],
			Drawable = new HashSet<IRenderer>(),
			LowerDetails = new HashSet<IRenderer>(),
		};

		using (Assert.Multiple())
		{
			await Assert.That(scene.IndexOf(first)).IsEqualTo(0);
			await Assert.That(scene.IndexOf(second)).IsEqualTo(1);
			await Assert.That(scene.IndexOf(stranger)).IsEqualTo(-1).Because("an equal object is not the same one");
			await Assert.That(scene.IndexOf(null)).IsEqualTo(-1);
			await Assert.That(scene.GetRoot(0)).IsEqualTo(0);
			await Assert.That(scene.GetRoot(1)).IsEqualTo(0);
			await Assert.That(scene.Token.Length).IsEqualTo(16);
			await Assert.That(ViewerScene.CreateToken()).IsNotEqualTo(scene.Token);
		}
	}
}
