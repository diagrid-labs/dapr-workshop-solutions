using Dapr.Client;
using Dapr.Workflow;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using PizzaWorkflow.Activities;
using PizzaWorkflow.Models;

namespace DaprWorkshop.Tests;

public class WorkflowActivityTests
{
    private static Order NewOrder() => new()
    {
        OrderId = "123",
        PizzaType = "margherita",
        Size = "large",
        Customer = new Customer { Name = "Ada", Address = "1 Main St", Phone = "555-0100" }
    };

    // None of the activities read the context, and WorkflowActivityContext has no constructor a substitute can use.
    private static WorkflowActivityContext Context() => null!;

    // DaprClient.InvokeMethodAsync<TRequest, TResponse> is not virtual: it builds a request with
    // CreateInvokeMethodRequest and sends it with InvokeMethodAsync<TResponse>(HttpRequestMessage).
    // Both of those are abstract, so they are what gets substituted.
    private static DaprClient ClientAnswering(Order response)
    {
        var client = Substitute.For<DaprClient>();
        client.CreateInvokeMethodRequest(
                Arg.Any<HttpMethod>(), Arg.Any<string>(), Arg.Any<string>(),
                Arg.Any<IReadOnlyCollection<KeyValuePair<string, string>>>(), Arg.Any<Order>())
            .Returns(_ => new HttpRequestMessage());
        client.InvokeMethodAsync<Order>(Arg.Any<HttpRequestMessage>(), Arg.Any<CancellationToken>())
            .Returns(response);
        return client;
    }

    private static void AssertInvoked(DaprClient client, string appId, string method, Order order) =>
        client.Received(1).CreateInvokeMethodRequest(
            HttpMethod.Post, appId, method,
            Arg.Any<IReadOnlyCollection<KeyValuePair<string, string>>>(), order);

    [Fact]
    public async Task StorefrontActivityPostsTheOrderToTheStorefrontService()
    {
        var order = NewOrder();
        var confirmed = NewOrder();
        confirmed.Status = "confirmed";
        var client = ClientAnswering(confirmed);

        var result = await new StorefrontActivity(client, NullLogger<StorefrontActivity>.Instance)
            .RunAsync(Context(), order);

        Assert.Same(confirmed, result);
        AssertInvoked(client, "pizza-storefront", "/storefront/order", order);
    }

    [Fact]
    public async Task CookingActivityPostsTheOrderToTheKitchenService()
    {
        var order = NewOrder();
        var cooked = NewOrder();
        cooked.Status = "cooked";
        var client = ClientAnswering(cooked);

        var result = await new CookingActivity(client, NullLogger<CookingActivity>.Instance)
            .RunAsync(Context(), order);

        Assert.Same(cooked, result);
        AssertInvoked(client, "pizza-kitchen", "cook", order);
    }

    [Fact]
    public async Task DeliveryActivityPostsTheOrderToTheDeliveryService()
    {
        var order = NewOrder();
        var delivered = NewOrder();
        delivered.Status = "delivered";
        var client = ClientAnswering(delivered);

        var result = await new DeliveryActivity(client, NullLogger<DeliveryActivity>.Instance)
            .RunAsync(Context(), order);

        Assert.Same(delivered, result);
        AssertInvoked(client, "pizza-delivery", "delivery", order);
    }

    [Fact]
    public async Task ValidationActivitySavesAPendingValidationStateAndReturnsTheOrder()
    {
        var order = NewOrder();
        var client = Substitute.For<DaprClient>();

        var result = await new ValidationActivity(client, NullLogger<ValidationActivity>.Instance)
            .RunAsync(Context(), order);

        Assert.Same(order, result);
        var save = Assert.Single(client.ReceivedCalls(), c => c.GetMethodInfo().Name == nameof(DaprClient.SaveStateAsync));
        var args = save.GetArguments();
        Assert.Equal("pizzastatestore", args[0]);
        Assert.Equal("validation_123", args[1]);
        Assert.Equal("{ OrderId = 123, Status = pending_validation }", args[2]!.ToString());
    }

    [Fact]
    public async Task ActivitiesRethrowWhenTheServiceCallFails()
    {
        var order = NewOrder();
        var client = Substitute.For<DaprClient>();
        client.CreateInvokeMethodRequest(
                Arg.Any<HttpMethod>(), Arg.Any<string>(), Arg.Any<string>(),
                Arg.Any<IReadOnlyCollection<KeyValuePair<string, string>>>(), Arg.Any<Order>())
            .Returns(_ => new HttpRequestMessage());
        client.InvokeMethodAsync<Order>(Arg.Any<HttpRequestMessage>(), Arg.Any<CancellationToken>())
            .Returns<Order>(_ => throw new InvalidOperationException("kitchen is down"));

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new CookingActivity(client, NullLogger<CookingActivity>.Instance).RunAsync(Context(), order));

        Assert.Equal("kitchen is down", error.Message);
    }
}
