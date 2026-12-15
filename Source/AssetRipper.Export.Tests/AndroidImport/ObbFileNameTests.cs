using AssetRipper.Import.Platforms.Android;

namespace AssetRipper.Export.Tests.AndroidImport;

internal class ObbFileNameTests
{
	[Test]
	[Arguments("main.42.com.example.game.obb", ObbRole.Main, 42, "com.example.game")]
	[Arguments("patch.43.com.example.game.obb", ObbRole.Patch, 43, "com.example.game")]
	[Arguments("main.0.a.b.obb", ObbRole.Main, 0, "a.b")]
	[Arguments("main.2147483647.com.Example_Studio.Game2.obb", ObbRole.Main, int.MaxValue, "com.Example_Studio.Game2")]
	[Arguments("main.007.com.example.game.obb", ObbRole.Main, 7, "com.example.game")]
	public async Task ConventionalNamesAreParsed(string fileName, ObbRole role, int versionCode, string packageName)
	{
		bool parsed = ObbFileName.TryParse(fileName, out ObbFileName name);
		using (Assert.Multiple())
		{
			await Assert.That(parsed).IsTrue();
			await Assert.That(name.Role).IsEqualTo(role);
			await Assert.That(name.VersionCode).IsEqualTo(versionCode);
			await Assert.That(name.PackageName).IsEqualTo(packageName);
		}
	}

	[Test]
	[Arguments(null)]
	[Arguments("")]
	[Arguments("main.obb")]
	[Arguments("main.42.obb")]
	[Arguments("main..com.example.game.obb")]
	[Arguments("main.-1.com.example.game.obb")]
	[Arguments("main.+1.com.example.game.obb")]
	[Arguments("main. 42.com.example.game.obb")]
	[Arguments("main.2147483648.com.example.game.obb")]
	[Arguments("main.42.game.obb")]
	[Arguments("main.42.com..game.obb")]
	[Arguments("main.42.com.1game.obb")]
	[Arguments("main.42.com.ex-ample.obb")]
	[Arguments("main.42.com.example.game.")]
	[Arguments("main.42.com.example.game")]
	[Arguments("main.42.com.example.game.obb.zip")]
	[Arguments("main.42.com.example.game.OBB")]
	[Arguments("MAIN.42.com.example.game.obb")]
	[Arguments("Main.42.com.example.game.obb")]
	[Arguments("mainx.42.com.example.game.obb")]
	[Arguments("update.42.com.example.game.obb")]
	[Arguments("main.42.com.example.game (1).obb")]
	[Arguments("game.obb")]
	public async Task NonConventionalNamesAreRejected(string? fileName)
	{
		await Assert.That(ObbFileName.TryParse(fileName, out _)).IsFalse();
	}

	[Test]
	public async Task FormattingReproducesTheName()
	{
		bool parsed = ObbFileName.TryParse("patch.43.com.example.game.obb", out ObbFileName name);
		using (Assert.Multiple())
		{
			await Assert.That(parsed).IsTrue();
			await Assert.That(name.ToString()).IsEqualTo("patch.43.com.example.game.obb");
		}
	}
}
