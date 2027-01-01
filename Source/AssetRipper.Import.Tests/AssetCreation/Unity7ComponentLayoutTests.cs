using AssetRipper.Assets;
using AssetRipper.Primitives;
using AssetRipper.SourceGenerated;
using AssetRipper.SourceGenerated.Classes.ClassID_1931382934;
using AssetRipper.SourceGenerated.Classes.ClassID_215;
using AssetRipper.SourceGenerated.Classes.ClassID_328;
using AssetRipper.SourceGenerated.Classes.ClassID_57;
using System.Buffers.Binary;

namespace AssetRipper.Import.Tests.AssetCreation;

/// <summary>
/// Joints, reflection probes, video players and panel renderers of Unity 7 players, which have fields the known layouts lack.
/// </summary>
internal class Unity7ComponentLayoutTests
{
	private static readonly UnityVersion Unity7 = UnityVersion.Parse("7000.0.0a23");

	[Test]
	[Arguments(ClassIDType.HingeJoint)]
	[Arguments(ClassIDType.FixedJoint)]
	[Arguments(ClassIDType.CharacterJoint)]
	[Arguments(ClassIDType.SpringJoint)]
	[Arguments(ClassIDType.ConfigurableJoint)]
	public async Task JointIsReadable(ClassIDType classID)
	{
		IUnityObjectBase asset = Unity7AssetReader.Read(classID, Unity7, Unity7ComponentFixtures.Get(classID));

		await Assert.That(asset).IsAssignableTo<IJoint>();
		IJoint joint = (IJoint)asset;
		using (Assert.Multiple())
		{
			await Assert.That(joint.BreakForce_C57).IsEqualTo(float.PositiveInfinity);
			await Assert.That(joint.EnablePreprocessing_C57).IsTrue();
			await Assert.That(joint.MassScale_C57).IsEqualTo(1f);
			await Assert.That(joint.ConnectedMassScale_C57).IsEqualTo(1f);
		}
	}

	[Test]
	public async Task ReflectionProbeKeepsWhatComesAfterTheExposure()
	{
		byte[] data = Unity7ComponentFixtures.Get(ClassIDType.ReflectionProbe);
		BinaryPrimitives.WriteSingleLittleEndian(data.AsSpan(104), 2.5f);

		IUnityObjectBase asset = Unity7AssetReader.Read(ClassIDType.ReflectionProbe, Unity7, data);

		await Assert.That(asset).IsAssignableTo<IReflectionProbe>();
		IReflectionProbe probe = (IReflectionProbe)asset;
		using (Assert.Multiple())
		{
			await Assert.That(probe.IntensityMultiplier).IsEqualTo(1f);
			await Assert.That(probe.BlendDistance).IsEqualTo(1f).Because("this is the default, and 2.5 is the exposure");
			await Assert.That(probe.Importance_Int16).IsEqualTo((short)1);
		}
	}

	[Test]
	public async Task VideoPlayerKeepsWhatComesAfterTheTonemapMode()
	{
		byte[] data = Unity7ComponentFixtures.Get(ClassIDType.VideoPlayer);
		BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(108), 3);

		IUnityObjectBase asset = Unity7AssetReader.Read(ClassIDType.VideoPlayer, Unity7, data);

		await Assert.That(asset).IsAssignableTo<IVideoPlayer>();
		IVideoPlayer player = (IVideoPlayer)asset;
		using (Assert.Multiple())
		{
			await Assert.That(player.PlaybackSpeed).IsEqualTo(1f);
			await Assert.That(player.AudioOutputMode).IsEqualTo(2);
			await Assert.That(player.WaitForFirstFrame).IsTrue();
		}
	}

	[Test]
	public async Task PanelRendererIsReadWithoutItsNewFields()
	{
		byte[] data = Unity7ComponentFixtures.Get(ClassIDType.PanelRenderer);
		BinaryPrimitives.WriteSingleLittleEndian(data.AsSpan(data.Length - sizeof(float)), 7);

		IUnityObjectBase asset = Unity7AssetReader.Read(ClassIDType.PanelRenderer, Unity7, data);

		await Assert.That(asset).IsAssignableTo<IPanelRenderer>();
		IPanelRenderer panel = (IPanelRenderer)asset;
		using (Assert.Multiple())
		{
			await Assert.That(panel.WorldSpaceWidth).IsEqualTo(1920f);
			await Assert.That(panel.WorldSpaceHeight).IsEqualTo(1080f);
		}
	}
}
