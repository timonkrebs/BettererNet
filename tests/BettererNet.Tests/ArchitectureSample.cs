// Two parts of an application, for the test of rules about slices. One of them depends on the other.
namespace BettererNet.Tests.Slices.Orders
{
    internal sealed class Order
    {
        public Prices.Price? Price { get; init; }
    }
}

namespace BettererNet.Tests.Slices.Prices
{
    internal sealed class Price;
}
