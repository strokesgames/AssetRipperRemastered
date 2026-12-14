using AssetRipper.GUI.Web.UpdateCheck;

namespace AssetRipper.GUI.Web.Tests.UpdateCheck;

internal class ReleaseVersionTests
{
	/// <summary>
	/// Versions in strictly ascending order.
	/// </summary>
	private static readonly string[] Ascending =
	[
		"0.0.1",
		"1.9.9-remastered.9",
		"2.0.0",
		"2.0.0-remastered.1",
		"2.0.0-remastered.2",
		"2.0.0-remastered.10",
		"2.0.1",
		"2.0.1-remastered.1",
		"2.1.0",
		"10.0.0",
	];

	[Test]
	[Arguments("2.0.0", 2, 0, 0, 0, "2.0.0")]
	[Arguments("v2.0.0", 2, 0, 0, 0, "2.0.0")]
	[Arguments("2.0.0-remastered.1", 2, 0, 0, 1, "2.0.0-remastered.1")]
	[Arguments("2.0.0-remastered", 2, 0, 0, 0, "2.0.0")]
	[Arguments("2.0.0-remastered+abcdef", 2, 0, 0, 0, "2.0.0")]
	[Arguments("v2.0.0-remastered.12", 2, 0, 0, 12, "2.0.0-remastered.12")]
	[Arguments("2.0.0-remastered.1+abcdef", 2, 0, 0, 1, "2.0.0-remastered.1")]
	[Arguments("2.0.0+0123456789abcdef0123456789abcdef01234567", 2, 0, 0, 0, "2.0.0")]
	[Arguments("v2.0.0-remastered.3+build.5", 2, 0, 0, 3, "2.0.0-remastered.3")]
	[Arguments("V10.20.30-remastered.4", 10, 20, 30, 4, "10.20.30-remastered.4")]
	[Arguments("0.0.0", 0, 0, 0, 0, "0.0.0")]
	public async Task AcceptedFormsAreParsed(string text, int major, int minor, int patch, int release, string normalized)
	{
		bool parsed = ReleaseVersion.TryParse(text, out ReleaseVersion version);
		using (Assert.Multiple())
		{
			await Assert.That(parsed).IsTrue();
			await Assert.That(version.Major).IsEqualTo(major);
			await Assert.That(version.Minor).IsEqualTo(minor);
			await Assert.That(version.Patch).IsEqualTo(patch);
			await Assert.That(version.Release).IsEqualTo(release);
			await Assert.That(version.ToString()).IsEqualTo(normalized);
		}
	}

	[Test]
	[Arguments(null)]
	[Arguments("")]
	[Arguments(" ")]
	[Arguments("2")]
	[Arguments("2.0")]
	[Arguments("2.0.0.0")]
	[Arguments("v")]
	[Arguments("vv2.0.0")]
	[Arguments("x2.0.0")]
	[Arguments(" 2.0.0")]
	[Arguments("2.0.0 ")]
	[Arguments("2.0.0\n")]
	[Arguments("02.0.0")]
	[Arguments("2.00.0")]
	[Arguments("2.0.0-r")]
	[Arguments("2.0.0-remastered.0")]
	[Arguments("2.0.0-remastered.01")]
	[Arguments("2.0.0-R1")]
	[Arguments("2.0.0-remastered.1.1")]
	[Arguments("2.0.0-remastered.1-remastered.2")]
	[Arguments("2.0.0-rc1")]
	[Arguments("2.0.0-beta")]
	[Arguments("2.0.0-R1")]
	[Arguments("2.0.0-remastered.local+abcdef")]
	[Arguments("2.0.0-remastered.ci.42")]
	[Arguments("2.0.0-Remastered.1")]
	[Arguments("2.0.0+")]
	[Arguments("2.0.0-remastered.1+")]
	[Arguments("2.0.0+abc+def")]
	[Arguments("2.0.0+ab_cd")]
	[Arguments("2.0.0-remastered.1+<script>")]
	[Arguments("2.0.0-remastered.99999999999")]
	[Arguments("99999999999.0.0")]
	[Arguments("٢.٠.٠")]
	public async Task AnythingElseIsNotAVersion(string? text)
	{
		bool parsed = ReleaseVersion.TryParse(text, out ReleaseVersion version);
		using (Assert.Multiple())
		{
			await Assert.That(parsed).IsFalse();
			await Assert.That(version).IsEqualTo(default(ReleaseVersion));
		}
	}

	[Test]
	[Arguments("2.0.0", "2.0.0-remastered.1")]
	[Arguments("2.0.0-remastered.1", "2.0.0-remastered.2")]
	[Arguments("2.0.0-remastered.2", "2.0.1")]
	[Arguments("2.0.1", "2.0.1-remastered.1")]
	[Arguments("2.0.0-remastered.9", "2.0.0-remastered.10")]
	[Arguments("2.0.0-remastered.99", "2.0.1")]
	[Arguments("2.9.0", "2.10.0")]
	[Arguments("v2.0.0-remastered.1+zzz", "2.0.0-remastered.2+aaa")]
	public async Task LowerVersionSortsBeforeHigherVersion(string lower, string higher)
	{
		ReleaseVersion a = Parse(lower);
		ReleaseVersion b = Parse(higher);
		using (Assert.Multiple())
		{
			await Assert.That(a.CompareTo(b) < 0).IsTrue();
			await Assert.That(b.CompareTo(a) > 0).IsTrue();
			await Assert.That(a < b).IsTrue();
			await Assert.That(a <= b).IsTrue();
			await Assert.That(b > a).IsTrue();
			await Assert.That(b >= a).IsTrue();
			await Assert.That(a > b).IsFalse();
			await Assert.That(a == b).IsFalse();
		}
	}

	[Test]
	public async Task EveryPairOfTheOrderingTableComparesByPosition()
	{
		using (Assert.Multiple())
		{
			for (int i = 0; i < Ascending.Length; i++)
			{
				for (int j = 0; j < Ascending.Length; j++)
				{
					int expected = i.CompareTo(j);
					int actual = Math.Sign(Parse(Ascending[i]).CompareTo(Parse(Ascending[j])));
					await Assert.That(actual).IsEqualTo(expected).Because($"{Ascending[i]} compared with {Ascending[j]}");
				}
			}
		}
	}

	[Test]
	[Arguments("2.0.0-remastered.1", "v2.0.0-remastered.1")]
	[Arguments("2.0.0-remastered.1", "2.0.0-remastered.1+abcdef")]
	[Arguments("v2.0.0", "2.0.0+0123456789")]
	public async Task PrefixAndBuildMetadataDoNotChangeTheVersion(string first, string second)
	{
		ReleaseVersion a = Parse(first);
		ReleaseVersion b = Parse(second);
		using (Assert.Multiple())
		{
			await Assert.That(a.CompareTo(b)).IsEqualTo(0);
			await Assert.That(a).IsEqualTo(b);
			await Assert.That(a == b).IsTrue();
			await Assert.That(a.ToString()).IsEqualTo(b.ToString());
		}
	}

	private static ReleaseVersion Parse(string text)
	{
		return ReleaseVersion.TryParse(text, out ReleaseVersion version) ? version : throw new ArgumentException($"Not a version: {text}", nameof(text));
	}
}
