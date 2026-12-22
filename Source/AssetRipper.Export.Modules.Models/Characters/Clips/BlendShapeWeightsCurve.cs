namespace AssetRipper.Export.Modules.Models.Characters.Clips;

/// <summary>
/// The weights of all morph targets of one mesh, for the curves of some of its blend shapes.
/// </summary>
/// <param name="layout">The morph targets of the mesh.</param>
/// <param name="restWeights">The weights of the targets that no curve moves.</param>
/// <param name="sliders">The curve of each channel that the clip moves.</param>
internal sealed class BlendShapeWeightsCurve(BlendShapeLayout layout, IReadOnlyList<float> restWeights, IReadOnlyDictionary<int, ScalarCurve> sliders) : ValueCurve<ArraySegment<float>>
{
	public override ArraySegment<float> Evaluate(float time) => GetWeights(slider => slider.Evaluate(time));

	public override ArraySegment<float> EvaluateBefore(float time) => GetWeights(slider => slider.EvaluateBefore(time));

	public override void AddKeyTimes(float end, ISet<float> times)
	{
		foreach ((int channel, ScalarCurve slider) in sliders)
		{
			slider.AddKeyTimes(end, times);
			// The weights change their direction where the slider passes a frame, and they stop where it leaves its range.
			slider.AddCrossings(0, end, times);
			foreach (float frame in layout.Channels[channel].FrameWeights)
			{
				slider.AddCrossings(frame, end, times);
			}
		}
	}

	/// <summary>
	/// The weights that the targets of a renderer have when no clip plays.
	/// </summary>
	/// <param name="renderer">A renderer whose <see cref="CharacterRenderer.BlendShapes"/> are not null.</param>
	public static float[] GetRestWeights(CharacterRenderer renderer)
	{
		return renderer.BlendShapes!.GetTargetWeights(renderer.Renderer.BlendShapeWeights ?? []);
	}

	private float[] GetWeights(Func<ScalarCurve, float> evaluate)
	{
		float[] weights = restWeights.ToArray();
		foreach ((int channel, ScalarCurve slider) in sliders)
		{
			layout.SetWeight(channel, evaluate(slider), weights);
		}
		return weights;
	}
}
