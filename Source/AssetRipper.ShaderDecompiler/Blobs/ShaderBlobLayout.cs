namespace AssetRipper.ShaderDecompiler.Blobs;

/// <summary>
/// The version gates of the sub-program blob layout.
/// </summary>
internal static class ShaderBlobLayout
{
	/// <summary>
	/// Local keywords are stored separately from global keywords from 2019.1 until 2021.2.
	/// </summary>
	public static bool HasLocalKeywords(UnityVersion version)
	{
		return version.GreaterThanOrEquals(2019) && !HasMergedKeywords(version);
	}

	/// <summary>
	/// From 2021.2 the blob stores one keyword list and the authoritative names come from the serialized shader.
	/// </summary>
	public static bool HasMergedKeywords(UnityVersion version)
	{
		return version.GreaterThanOrEquals(2021, 2);
	}

	/// <summary>
	/// UAV parameters exist from 5.5.
	/// </summary>
	public static bool HasUavParameters(UnityVersion version)
	{
		return version.GreaterThanOrEquals(5, 5);
	}

	/// <summary>
	/// Inline sampler parameters exist from 2017.1.
	/// </summary>
	public static bool HasSamplerParameters(UnityVersion version)
	{
		return version.GreaterThanOrEquals(2017, 1);
	}

	/// <summary>
	/// Texture parameters carry a multisampled flag from 2017.3.
	/// </summary>
	public static bool HasMultisampled(UnityVersion version)
	{
		return version.GreaterThanOrEquals(2017, 3);
	}

	/// <summary>
	/// The temp register statistic exists from 5.5.
	/// </summary>
	public static bool HasStatsTempRegister(UnityVersion version)
	{
		return version.GreaterThanOrEquals(5, 5);
	}

	/// <summary>
	/// Constant buffers carry struct parameters from 2017.3.
	/// </summary>
	public static bool HasStructParameters(UnityVersion version)
	{
		return version.GreaterThanOrEquals(2017, 3);
	}

	/// <summary>
	/// Texture parameters use the packed dimension and multisample value from 2018.2.
	/// </summary>
	public static bool HasNewTextureParameters(UnityVersion version)
	{
		return version.GreaterThanOrEquals(2018, 2);
	}

	/// <summary>
	/// The blob version number Unity writes at the start of every sub-program entry.
	/// </summary>
	public static int GetExpectedProgramVersion(UnityVersion version)
	{
		if (version.Equals(5, 3))
		{
			return 201509030;
		}
		if (version.Equals(5, 4))
		{
			return 201510240;
		}
		if (version.Equals(5, 5))
		{
			return 201608170;
		}
		if (version.LessThan(2017, 3))
		{
			return 201609010;
		}
		if (version.LessThan(2018, 2))
		{
			return 201708220;
		}
		if (version.LessThan(2019))
		{
			return 201802150;
		}
		if (version.LessThan(2021, 2))
		{
			return 201806140;
		}
		return 202012090;
	}
}
