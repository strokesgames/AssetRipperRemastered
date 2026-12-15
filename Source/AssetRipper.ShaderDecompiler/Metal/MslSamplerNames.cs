using AssetRipper.ShaderDecompiler.Metal.Syntax;
using AssetRipper.ShaderDecompiler.Validation;
using System.Text;

namespace AssetRipper.ShaderDecompiler.Metal;

/// <summary>
/// Names <c>constexpr</c> MSL samplers so that Unity recognizes them as inline sampler states.
/// </summary>
/// <remarks>
/// Unity compiles an HLSL sampler whose name contains a filter and a wrap mode, such as <c>sampler_LinearClamp</c>, into a
/// <c>constexpr</c> sampler with those states on Metal, keeping the name. A name Unity would not accept (see
/// <see cref="UnitySamplerNameValidator"/>) is rebuilt from the sampler's arguments in Unity's naming scheme.
/// </remarks>
internal static class MslSamplerNames
{
	/// <summary>
	/// The HLSL name of a <c>constexpr</c> sampler.
	/// </summary>
	/// <param name="name">The MSL variable name.</param>
	/// <param name="arguments">The constructor arguments, such as <c>filter::linear</c>.</param>
	public static string GetInlineName(string name, IReadOnlyList<MslExpression> arguments)
	{
		if (UnitySamplerNameValidator.IsInlineSamplerName(name))
		{
			return name;
		}
		string filter = "Point";
		string mipFilter = string.Empty;
		string? addressU = null;
		string? addressV = null;
		string? addressW = null;
		foreach (string argument in GetNames(arguments))
		{
			int separator = argument.IndexOf("::", StringComparison.Ordinal);
			if (separator < 0)
			{
				continue;
			}
			string key = argument[..separator];
			string value = argument[(separator + 2)..];
			switch (key)
			{
				case "filter":
				case "min_filter":
				case "mag_filter":
					if (value == "linear")
					{
						filter = "Linear";
					}
					break;
				case "mip_filter":
					mipFilter = value;
					break;
				case "address":
					addressU = addressV = addressW = GetWrapName(value);
					break;
				case "s_address":
					addressU = GetWrapName(value);
					break;
				case "t_address":
					addressV = GetWrapName(value);
					break;
				case "r_address":
					addressW = GetWrapName(value);
					break;
			}
		}
		if (filter == "Linear" && mipFilter == "linear")
		{
			filter = "Trilinear";
		}
		addressU ??= "Clamp";
		addressV ??= "Clamp";
		addressW ??= "Clamp";
		StringBuilder builder = new("sampler_");
		builder.Append(filter);
		if (addressU == addressV && addressV == addressW)
		{
			builder.Append(addressU);
		}
		else
		{
			builder.Append(addressU).Append("U_").Append(addressV).Append("V_").Append(addressW).Append('W');
		}
		if (IsComparison(arguments))
		{
			builder.Append("Compare");
		}
		return builder.ToString();
	}

	/// <summary>
	/// Whether the sampler arguments set a comparison function.
	/// </summary>
	public static bool IsComparison(IReadOnlyList<MslExpression> arguments)
	{
		return GetNames(arguments).Any(a => a.StartsWith("compare_func::", StringComparison.Ordinal) && a != "compare_func::none");
	}

	private static IEnumerable<string> GetNames(IReadOnlyList<MslExpression> arguments)
	{
		return arguments.OfType<MslIdentifierExpression>().Select(a => a.Name);
	}

	private static string GetWrapName(string address)
	{
		return address switch
		{
			"repeat" => "Repeat",
			"mirrored_repeat" => "Mirror",
			_ => "Clamp",
		};
	}
}
