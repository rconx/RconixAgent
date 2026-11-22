using RconixAgent.Logging;

namespace RconixAgent.Tests.Logging;

public sealed class LoggerExtensionsTests
{
    [Fact]
    public void ErrorIsDescribedWithItsInnerErrorsOnce()
    {
        InvalidOperationException error = new("Unable to connect",
            new IOException("Connection refused", new IOException("Connection refused")));

        Assert.Equal("Unable to connect: Connection refused", LoggerExtensions.DescribeError(error));
    }

    [Fact]
    public void AggregateErrorIsDescribedByTheFirstErrorItHolds()
    {
        // As the socket reports a server that did not answer a PING in time
        OperationCanceledException error = new("Aborted",
            new AggregateException(new TimeoutException("No Pong frame"), new IOException("Operation canceled")));

        Assert.Equal("Aborted: No Pong frame", LoggerExtensions.DescribeError(error));
    }

    [Fact]
    public void ErrorWithoutMessageIsDescribedByItsType()
    {
        Assert.Equal("AggregateException", LoggerExtensions.DescribeError(new AggregateException(" ")));
    }
}
