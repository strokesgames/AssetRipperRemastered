using AssetRipper.GUI.Web.MCP;

namespace AssetRipper.GUI.Web.Tests.Mcp;

internal class McpPagingTests
{
	[Test]
	public async Task CursorResumesAtTheNextOffset()
	{
		int hash = McpPaging.HashFilter("door", null);
		string cursor = McpPaging.EncodeCursor(7, 50, hash);
		McpPaging paging = McpPaging.Resolve(null, 25, cursor, 25, 500, 7, hash);

		using (Assert.Multiple())
		{
			await Assert.That(paging.Offset).IsEqualTo(50);
			await Assert.That(paging.Limit).IsEqualTo(25);
		}
	}

	[Test]
	public async Task CursorFromAnotherGameIsStale()
	{
		string cursor = McpPaging.EncodeCursor(7, 50, 1);
		McpToolException? exception = Catch(() => McpPaging.Resolve(null, null, cursor, 25, 500, 8, 1));

		await Assert.That(exception?.Code).IsEqualTo(McpErrorCode.StaleCursor);
	}

	[Test]
	public async Task CursorFromOtherFiltersIsStale()
	{
		string cursor = McpPaging.EncodeCursor(7, 50, McpPaging.HashFilter("door"));
		McpToolException? exception = Catch(() => McpPaging.Resolve(null, null, cursor, 25, 500, 7, McpPaging.HashFilter("crate")));

		await Assert.That(exception?.Code).IsEqualTo(McpErrorCode.StaleCursor);
	}

	[Test]
	public async Task GarbageCursorIsInvalid()
	{
		McpToolException? exception = Catch(() => McpPaging.Resolve(null, null, "not a cursor!", 25, 500, 7, 0));

		await Assert.That(exception?.Code).IsEqualTo(McpErrorCode.InvalidArgument);
	}

	[Test]
	public async Task LimitIsClamped()
	{
		using (Assert.Multiple())
		{
			await Assert.That(McpPaging.Resolve(null, 100000, null, 25, 500, 1, 0).Limit).IsEqualTo(500);
			await Assert.That(McpPaging.Resolve(-5, 0, null, 25, 500, 1, 0).Limit).IsEqualTo(1);
			await Assert.That(McpPaging.Resolve(-5, null, null, 25, 500, 1, 0).Offset).IsEqualTo(0);
		}
	}

	[Test]
	public async Task ResponseBudgetIsClamped()
	{
		using (Assert.Multiple())
		{
			await Assert.That(McpResponse.ClampBudget(null)).IsEqualTo(McpResponse.DefaultMaxBytes);
			await Assert.That(McpResponse.ClampBudget(1)).IsEqualTo(McpResponse.MinMaxBytes);
			await Assert.That(McpResponse.ClampBudget(int.MaxValue)).IsEqualTo(McpResponse.MaxMaxBytes);
		}
	}

	private static McpToolException? Catch(Action action)
	{
		try
		{
			action();
			return null;
		}
		catch (McpToolException ex)
		{
			return ex;
		}
	}
}
