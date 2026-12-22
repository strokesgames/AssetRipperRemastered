using AssetRipper.Export.Modules.Models.Characters.Clips;
using AssetRipper.Primitives;
using AssetRipper.SourceGenerated;
using AssetRipper.SourceGenerated.Classes.ClassID_74;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Extensions.Enums.AnimationClip;
using AssetRipper.SourceGenerated.Extensions.Enums.AnimationClip.GenericBinding;
using AssetRipper.SourceGenerated.Subclasses.Clip;
using System.Numerics;

namespace AssetRipper.Export.Tests.Models.Characters.Clips;

/// <summary>
/// Clips without curves for a model, and the reason that is given for each.
/// </summary>
internal class ClipReaderTests
{
	[Test]
	public async Task AClipIsReadOnce()
	{
		TestClip clip = new TestClip(new ModelTestGame(), "Clip", 1).AddConstant("Hips", TransformType.Translation, Vector4.One);
		ClipReader reader = new();

		using (Assert.Multiple())
		{
			await Assert.That(reader.TryRead(clip.Clip, out ClipCurves? first, out _)).IsTrue();
			await Assert.That(reader.TryRead(clip.Clip, out ClipCurves? second, out _)).IsTrue();
			await Assert.That(second).IsSameReferenceAs(first);
		}
	}

	[Test]
	[Arguments((uint)HumanoidMuscleType.Limbs)]
	[Arguments((uint)HumanoidMuscleType.Muscles)]
	[Arguments((uint)HumanoidMuscleType.Last - 1)]
	public async Task HumanoidClipsAreRefused(uint attribute)
	{
		TestClip clip = CreateClip().AddOther("", ClassIDType.Animator, attribute, (byte)BindingCustomType.AnimatorMuscle);

		await Assert.That(GetReason(clip.Clip)).IsEqualTo(ClipReader.HumanoidReason);
	}

	/// <summary>
	/// The movement of a whole character and the parameters of its controller have the same type of binding as muscles. A dog in one
	/// installed game has 113 clips with bones and the seven curves of the root.
	/// </summary>
	[Test]
	[Arguments((uint)HumanoidMuscleType.Motion)]
	[Arguments((uint)HumanoidMuscleType.Root)]
	[Arguments((uint)HumanoidMuscleType.Limbs - 1)]
	[Arguments((uint)HumanoidMuscleType.Last)]
	[Arguments(0x12345678u)]
	public async Task OtherCurvesOfTheAnimatorAreNotHumanoid(uint attribute)
	{
		TestClip clip = CreateClip().AddOther("", ClassIDType.Animator, attribute, (byte)BindingCustomType.AnimatorMuscle);

		await Assert.That(GetReason(clip.Clip)).IsNull();
	}

	[Test]
	public async Task OtherPropertiesHaveNoPlaceInAFile()
	{
		TestClip clip = new TestClip(new ModelTestGame(), "Clip", 1).AddOther("", ClassIDType.GameObject, 5, (byte)BindingCustomType.None);

		await Assert.That(GetReason(clip.Clip)).IsEqualTo(ClipReader.OtherPropertiesReason);
	}

	[Test]
	public async Task AnEmptyClipIsRefused()
	{
		await Assert.That(GetReason(new TestClip(new ModelTestGame(), "Clip", 1).Clip)).IsEqualTo(ClipReader.NoCurvesReason);
	}

	[Test]
	public async Task OldClipsAreRefused()
	{
		IAnimationClip clip = new ModelTestGame(UnityVersion.Parse("4.2.2f1")).Collection.CreateAnimationClip();
		clip.AnimationType_C74 = 2;

		await Assert.That(GetReason(clip)).IsEqualTo(ClipReader.OldVersionReason);
	}

	[Test]
	public async Task DamagedClipsAreRefused()
	{
		TestClip withoutCurves = CreateClip();
		withoutCurves.MuscleClip.Clip.Data.ConstantClip!.Data.Clear();
		TestClip withCutFrames = new TestClip(new ModelTestGame(), "Clip", 1).AddSteps("Hips", TransformType.Translation, (0, Vector4.One));
		withCutFrames.MuscleClip.Clip.Data.StreamedClip.Data.RemoveAt(5);
		TestClip withUnknownProperty = CreateClip();
		withUnknownProperty.LastBinding.Attribute = 9;

		using (Assert.Multiple())
		{
			await Assert.That(GetReason(withoutCurves.Clip)).IsEqualTo(ClipReader.DamagedReason);
			await Assert.That(GetReason(withCutFrames.Clip)).IsEqualTo(ClipReader.DamagedReason);
			await Assert.That(GetReason(withUnknownProperty.Clip)).IsEqualTo(ClipReader.DamagedReason);
		}
	}

	/// <summary>
	/// The numbers would ask for more memory than any computer has, and a full memory costs the whole file its characters.
	/// </summary>
	[Test]
	[Arguments("samples")]
	[Arguments("dense curves")]
	[Arguments("streamed curves")]
	[Arguments("streamed keys")]
	public async Task DamagedCountsReserveNoMemory(string damage)
	{
		// This version stores the number of streamed curves with 32 bits.
		TestClip clip = new TestClip(new ModelTestGame(UnityVersion.Parse("2017.4.40f1")), "Clip", 1)
			.AddSteps("Hips", TransformType.Translation, (0, Vector4.One))
			.AddSamples("Spine", TransformType.Translation, 0, 10, Vector4.One, Vector4.One);
		IClip data = clip.MuscleClip.Clip.Data;
		switch (damage)
		{
			case "samples":
				data.DenseClip.FrameCount = int.MaxValue;
				break;
			case "dense curves":
				data.DenseClip.CurveCount = uint.MaxValue;
				break;
			case "streamed curves":
				data.StreamedClip.CurveCount_UInt32 = int.MaxValue;
				break;
			default:
				// The first two numbers are an empty frame, and the frame after it starts with its time.
				data.StreamedClip.Data[3] = int.MaxValue;
				break;
		}

		await Assert.That(GetReason(clip.Clip)).IsEqualTo(ClipReader.DamagedReason);
	}

	private static TestClip CreateClip()
	{
		return new TestClip(new ModelTestGame(), "Clip", 1).AddConstant("Hips", TransformType.Translation, Vector4.One);
	}

	private static string? GetReason(IAnimationClip clip)
	{
		return new ClipReader().TryRead(clip, out _, out string? reason) ? null : reason;
	}
}
