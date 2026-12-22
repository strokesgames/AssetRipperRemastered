namespace AssetRipper.Export.Modules.Models.Characters;

/// <summary>
/// Which morph targets of a file belong to which blend shapes of a mesh, and what weights they need.
/// </summary>
/// <remarks>
/// glTF has no frames, so every frame gets a target of its own. Unity goes from one frame to the next in a straight line,
/// which two targets can do as well: while one fades out, the other one fades in. Channels come in the order of the mesh, and
/// the frames of a channel come one after the other.
/// </remarks>
internal sealed class BlendShapeLayout
{
	private readonly int[] firstTargets;
	private readonly Dictionary<uint, int> channelsByHash = new();

	public BlendShapeLayout(IReadOnlyList<BlendShapeChannel> channels)
	{
		Channels = channels;
		firstTargets = new int[channels.Count];
		List<string> targetNames = [];
		for (int i = 0; i < channels.Count; i++)
		{
			BlendShapeChannel channel = channels[i];
			firstTargets[i] = targetNames.Count;
			channelsByHash.TryAdd(channel.NameHash, i);
			for (int frame = 0; frame < channel.FrameWeights.Count; frame++)
			{
				bool isLast = frame == channel.FrameWeights.Count - 1;
				targetNames.Add(isLast ? channel.Name : FormattableString.Invariant($"{channel.Name} ({channel.FrameWeights[frame]})"));
			}
		}
		TargetNames = targetNames;
	}

	public IReadOnlyList<BlendShapeChannel> Channels { get; }

	/// <summary>
	/// The number of morph targets that every primitive of the mesh needs.
	/// </summary>
	public int TargetCount => TargetNames.Count;

	/// <summary>
	/// The name of each target. The last frame has the name of the shape, the ones before it also their weight.
	/// </summary>
	public IReadOnlyList<string> TargetNames { get; }

	/// <summary>
	/// The target of the first frame of a channel.
	/// </summary>
	public int GetFirstTarget(int channel) => firstTargets[channel];

	/// <summary>
	/// Finds the channel that a curve moves.
	/// </summary>
	/// <param name="nameHash">The attribute of the curve's binding.</param>
	/// <param name="channel">The index of the channel.</param>
	public bool TryGetChannel(uint nameHash, out int channel) => channelsByHash.TryGetValue(nameHash, out channel);

	/// <summary>
	/// Calculates the target weights for one slider position of one channel.
	/// </summary>
	/// <remarks>
	/// Beyond the last frame, the line through the last two frames goes on.
	/// </remarks>
	/// <param name="channel">The index of the channel.</param>
	/// <param name="weight">The slider position, usually from 0 to 100.</param>
	/// <param name="targetWeights">The weights of all targets. Only those of the channel are changed.</param>
	public void SetWeight(int channel, float weight, Span<float> targetWeights)
	{
		IReadOnlyList<float> frames = Channels[channel].FrameWeights;
		if (frames.Count == 0)
		{
			return;
		}

		Span<float> targets = targetWeights.Slice(firstTargets[channel], frames.Count);
		targets.Clear();
		if (frames.Count == 1 || weight <= frames[0])
		{
			targets[0] = Divide(weight, frames[0]);
			return;
		}

		int upper = 1;
		while (upper < frames.Count - 1 && weight > frames[upper])
		{
			upper++;
		}
		float share = Divide(weight - frames[upper - 1], frames[upper] - frames[upper - 1]);
		targets[upper - 1] = 1 - share;
		targets[upper] = share;
	}

	/// <summary>
	/// The weights of all targets for the slider positions of a renderer.
	/// </summary>
	/// <param name="channelWeights">One position for each channel. Unity leaves out zeros at the end.</param>
	public float[] GetTargetWeights(IReadOnlyList<float> channelWeights)
	{
		float[] result = new float[TargetCount];
		for (int i = 0; i < Channels.Count && i < channelWeights.Count; i++)
		{
			SetWeight(i, channelWeights[i], result);
		}
		return result;
	}

	/// <summary>
	/// Divides, but takes a frame without a distance to the one before it as a switch.
	/// </summary>
	private static float Divide(float value, float distance)
	{
		return distance == 0 ? (value > 0 ? 1 : 0) : value / distance;
	}
}
