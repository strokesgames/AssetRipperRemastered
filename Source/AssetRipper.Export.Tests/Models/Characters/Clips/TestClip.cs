using AssetRipper.Export.Modules.Models.Characters;
using AssetRipper.Export.Modules.Models.Characters.Clips;
using AssetRipper.SourceGenerated;
using AssetRipper.SourceGenerated.Classes.ClassID_74;
using AssetRipper.SourceGenerated.Enums;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Extensions.Enums.AnimationClip;
using AssetRipper.SourceGenerated.Extensions.Enums.AnimationClip.GenericBinding;
using AssetRipper.SourceGenerated.Subclasses.Clip;
using AssetRipper.SourceGenerated.Subclasses.GenericBinding;
using AssetRipper.SourceGenerated.Subclasses.MuscleClipConstant;
using AssetRipper.SourceGenerated.Subclasses.ValueDelta;
using System.Numerics;

namespace AssetRipper.Export.Tests.Models.Characters.Clips;

/// <summary>
/// Makes a clip for an Animator with the data layout of a built game.
/// </summary>
/// <remarks>
/// Streamed curves have to be added first, then dense ones and then constant ones, because that is their order in a clip.
/// </remarks>
internal sealed class TestClip
{
	private readonly SortedDictionary<float, List<(int Index, CubicPolynomial Polynomial)>> frames = new();
	private readonly List<float[]> samples = [];
	private int streamedCount;

	/// <param name="game">The game that gets the clip.</param>
	/// <param name="name">The name of the clip.</param>
	/// <param name="stopTime">The end of the clip.</param>
	/// <param name="startTime">The start of the clip.</param>
	public TestClip(ModelTestGame game, string name, float stopTime, float startTime = 0)
	{
		Clip = game.Collection.CreateAnimationClip();
		Clip.Name_C74 = name;
		MuscleClip.StartTime = startTime;
		MuscleClip.StopTime = stopTime;
		WriteStreamedCurves();
	}

	public IAnimationClip Clip { get; }

	public IMuscleClipConstant MuscleClip => Clip.MuscleClip_C74!;

	private IClip Data => MuscleClip.Clip.Data;

	/// <summary>
	/// Adds a streamed curve with straight lines between the keys. The last value stays.
	/// </summary>
	public TestClip AddLines(string path, TransformType property, params (float Time, Vector4 Value)[] keys)
	{
		int dimension = property.GetDimension();
		return AddStreamed(path, property, keys.Select((key, i) => (key.Time, Enumerable.Range(0, dimension).Select(component =>
		{
			float slope = i < keys.Length - 1 ? (keys[i + 1].Value[component] - key.Value[component]) / (keys[i + 1].Time - key.Time) : 0;
			return new CubicPolynomial(0, 0, slope, key.Value[component]);
		}).ToArray())).ToArray());
	}

	/// <summary>
	/// Adds a streamed curve that keeps every value until the next key.
	/// </summary>
	public TestClip AddSteps(string path, TransformType property, params (float Time, Vector4 Value)[] keys)
	{
		int dimension = property.GetDimension();
		return AddStreamed(path, property, keys.Select(key => (key.Time, Enumerable.Range(0, dimension).Select(component => new CubicPolynomial(0, 0, 0, key.Value[component])).ToArray())).ToArray());
	}

	/// <summary>
	/// Adds a streamed curve with one polynomial for each component of each key.
	/// </summary>
	public TestClip AddStreamed(string path, TransformType property, params (float Time, CubicPolynomial[] Components)[] keys)
	{
		AddTransformBinding(path, property);
		AddFrames(keys);
		return this;
	}

	/// <summary>
	/// Adds the streamed curve of a blend shape with straight lines between the keys.
	/// </summary>
	public TestClip AddBlendShape(string path, string shape, params (float Time, float Value)[] keys)
	{
		AddBinding(path, ClassIDType.SkinnedMeshRenderer, ClipTargets.HashPath(shape), (byte)BindingCustomType.BlendShape);
		return AddLines(keys);
	}

	private TestClip AddLines((float Time, float Value)[] keys)
	{
		AddFrames(keys.Select((key, i) => (key.Time, new CubicPolynomial[]
		{
			new(0, 0, i < keys.Length - 1 ? (keys[i + 1].Value - key.Value) / (keys[i + 1].Time - key.Time) : 0, key.Value),
		})).ToArray());
		return this;
	}

	/// <summary>
	/// Adds a streamed curve of the Animator itself with straight lines between the keys.
	/// </summary>
	public TestClip AddAnimatorCurve(HumanoidMuscleType attribute, params (float Time, float Value)[] keys)
	{
		AddBinding("", ClassIDType.Animator, (uint)attribute, (byte)BindingCustomType.AnimatorMuscle);
		return AddLines(keys);
	}

	/// <summary>
	/// Adds a dense curve. All dense curves of a clip have the same number of samples.
	/// </summary>
	public TestClip AddSamples(string path, TransformType property, float beginTime, float sampleRate, params Vector4[] values)
	{
		AddTransformBinding(path, property);
		for (int i = 0; i < property.GetDimension(); i++)
		{
			samples.Add(values.Select(value => value[i]).ToArray());
		}
		Data.DenseClip.BeginTime = beginTime;
		Data.DenseClip.SampleRate = sampleRate;
		Data.DenseClip.FrameCount = values.Length;
		Data.DenseClip.CurveCount = (uint)samples.Count;
		Data.DenseClip.SampleArray.Clear();
		for (int frame = 0; frame < values.Length; frame++)
		{
			Data.DenseClip.SampleArray.AddRange(samples.Select(curve => curve[frame]));
		}
		return this;
	}

	/// <summary>
	/// Adds a constant curve.
	/// </summary>
	public TestClip AddConstant(string path, TransformType property, Vector4 value)
	{
		AddTransformBinding(path, property);
		for (int i = 0; i < property.GetDimension(); i++)
		{
			AddConstantValue(value[i]);
		}
		return this;
	}

	/// <summary>
	/// Adds a constant curve for something other than a Transform.
	/// </summary>
	public TestClip AddOther(string path, ClassIDType classID, uint attribute, byte customType)
	{
		AddBinding(path, classID, attribute, customType);
		AddConstantValue(1);
		return this;
	}

	/// <summary>
	/// Turns "Loop Pose" on and stores the first and last value of each curve.
	/// </summary>
	public TestClip SetLoopPose(params (float Start, float Stop)[] deltas)
	{
		MuscleClip.LoopTime = true;
		MuscleClip.LoopBlend = true;
		foreach ((float start, float stop) in deltas)
		{
			ValueDelta delta = MuscleClip.ValueArrayDelta.AddNew();
			delta.Start = start;
			delta.Stop = stop;
		}
		return this;
	}

	/// <summary>
	/// The last binding, to change it.
	/// </summary>
	public IGenericBinding LastBinding => Clip.ClipBindingConstant_C74!.GenericBindings[^1];

	private void AddConstantValue(float value) => Data.ConstantClip!.Data.Add(value);

	private void AddTransformBinding(string path, TransformType property)
	{
		AddBinding(path, ClassIDType.Transform, (uint)property, property is TransformType.EulerRotation ? (byte)RotationOrder.OrderZXY : (byte)0);
	}

	private IGenericBinding AddBinding(string path, ClassIDType classID, uint attribute, byte customType)
	{
		IGenericBinding binding = Clip.ClipBindingConstant_C74!.GenericBindings.AddNew();
		binding.Path = ClipTargets.HashPath(path);
		binding.Attribute = attribute;
		binding.CustomType = customType;
		binding.SetClassID(classID);
		return binding;
	}

	private void AddFrames((float Time, CubicPolynomial[] Components)[] keys)
	{
		foreach ((float time, CubicPolynomial[] components) in keys)
		{
			if (!frames.TryGetValue(time, out List<(int Index, CubicPolynomial Polynomial)>? frame))
			{
				frame = [];
				frames.Add(time, frame);
			}
			frame.AddRange(components.Select((component, i) => (streamedCount + i, component)));
		}
		streamedCount += keys[0].Components.Length;
		WriteStreamedCurves();
	}

	/// <summary>
	/// Writes one frame for all keys at the same time, with an empty one before the start and one after the end.
	/// </summary>
	private void WriteStreamedCurves()
	{
		if (Data.StreamedClip.Has_CurveCount_UInt32())
		{
			Data.StreamedClip.CurveCount_UInt32 = (uint)streamedCount;
		}
		else
		{
			Data.StreamedClip.CurveCount_UInt16 = (ushort)streamedCount;
		}
		Data.StreamedClip.Data.Clear();
		WriteFrame(float.MinValue, []);
		foreach ((float time, List<(int Index, CubicPolynomial Polynomial)> frame) in frames)
		{
			WriteFrame(time, frame);
		}
		WriteFrame(float.PositiveInfinity, []);
	}

	private void WriteFrame(float time, List<(int Index, CubicPolynomial Polynomial)> frame)
	{
		Data.StreamedClip.Data.Add(BitConverter.SingleToUInt32Bits(time));
		Data.StreamedClip.Data.Add((uint)frame.Count);
		foreach ((int index, CubicPolynomial polynomial) in frame)
		{
			Data.StreamedClip.Data.Add((uint)index);
			Data.StreamedClip.Data.AddRange(new double[] { polynomial.A, polynomial.B, polynomial.C, polynomial.D }.Select(value => BitConverter.SingleToUInt32Bits((float)value)));
		}
	}
}
