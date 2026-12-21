namespace AssetRipper.Export.Tests.ExportFailures;

/// <summary>
/// Which exceptions end an export and which only fail one collection.
/// </summary>
internal class ExportFailureTests
{
	[Test]
	public async Task OrdinaryExceptionsConcernOneCollection()
	{
		using (Assert.Multiple())
		{
			await Assert.That(ExportFailure.IsLimitedToOneCollection(new ArgumentException("translation"))).IsTrue();
			await Assert.That(ExportFailure.IsLimitedToOneCollection(new NullReferenceException())).IsTrue();
			await Assert.That(ExportFailure.IsLimitedToOneCollection(new PathTooLongException())).IsTrue();
			await Assert.That(ExportFailure.IsLimitedToOneCollection(new UnauthorizedAccessException())).IsTrue();
		}
	}

	[Test]
	public async Task CancellationAndExhaustedMemoryEndTheExport()
	{
		using (Assert.Multiple())
		{
			await Assert.That(ExportFailure.IsLimitedToOneCollection(new OperationCanceledException())).IsFalse();
			await Assert.That(ExportFailure.IsLimitedToOneCollection(new TaskCanceledException())).IsFalse();
			await Assert.That(ExportFailure.IsLimitedToOneCollection(new OutOfMemoryException())).IsFalse();
		}
	}

	[Test]
	[Arguments(unchecked((int)0x80070070))]
	[Arguments(unchecked((int)0x80070027))]
	[Arguments(28)]
	public async Task FullDiskEndsTheExport(int hResult)
	{
		await Assert.That(ExportFailure.IsLimitedToOneCollection(new IOException("The disk is full.", hResult))).IsFalse();
	}
}
