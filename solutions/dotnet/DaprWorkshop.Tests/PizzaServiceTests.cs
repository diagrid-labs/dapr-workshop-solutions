using Dapr.Client;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Delivery = PizzaDelivery;
using Kitchen = PizzaKitchen;
using Orders = PizzaOrder;
using Storefront = PizzaStorefront;

namespace DaprWorkshop.Tests;

public class OrderStateServiceTests
{
    private static Orders.Models.Order NewOrder(string status = "created") => new()
    {
        OrderId = "123",
        PizzaType = "margherita",
        Size = "large",
        Customer = new Orders.Models.Customer { Name = "Ada", Address = "1 Main St", Phone = "555-0100" },
        Status = status
    };

    private static Orders.Services.OrderStateService Service(DaprClient client) =>
        new(client, NullLogger<Orders.Services.OrderStateService>.Instance);

    [Fact]
    public async Task UpdateSavesTheOrderUnderTheOrderKeyInThePizzaStateStore()
    {
        var client = Substitute.For<DaprClient>();
        var order = NewOrder("confirmed");

        var result = await Service(client).UpdateOrderStateAsync(order);

        Assert.Same(order, result);
        await client.Received(1).SaveStateAsync(
            "pizzastatestore", "order_123", order, null, null, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task UpdateKeepsTheNewStatusWhenThereIsExistingState()
    {
        var client = Substitute.For<DaprClient>();
        client.GetStateAsync<Orders.Models.Order>(
                "pizzastatestore", "order_123", null, null, Arg.Any<CancellationToken>())
            .Returns(NewOrder("created"));
        var update = NewOrder("cooked");

        var result = await Service(client).UpdateOrderStateAsync(update);

        Assert.Equal("cooked", result.Status);
        await client.Received(1).SaveStateAsync(
            "pizzastatestore", "order_123", update, null, null, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task GetReturnsTheStoredOrder()
    {
        var client = Substitute.For<DaprClient>();
        var stored = NewOrder("delivered");
        client.GetStateAsync<Orders.Models.Order>(
                "pizzastatestore", "order_123", null, null, Arg.Any<CancellationToken>())
            .Returns(stored);

        Assert.Same(stored, await Service(client).GetOrderAsync("123"));
    }

    [Fact]
    public async Task GetReturnsNullWhenTheOrderIsUnknown()
    {
        var client = Substitute.For<DaprClient>();
        client.GetStateAsync<Orders.Models.Order>(
                Arg.Any<string>(), Arg.Any<string>(), null, null, Arg.Any<CancellationToken>())
            .Returns((Orders.Models.Order?)null);

        Assert.Null(await Service(client).GetOrderAsync("999"));
    }

    [Fact]
    public async Task DeleteRemovesTheOrderKeyAndReturnsTheId()
    {
        var client = Substitute.For<DaprClient>();

        var id = await Service(client).DeleteOrderAsync("123");

        Assert.Equal("123", id);
        await client.Received(1).DeleteStateAsync(
            "pizzastatestore", "order_123", null, null, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task UpdateRethrowsWhenTheStateStoreFails()
    {
        var client = Substitute.For<DaprClient>();
        client.SaveStateAsync("pizzastatestore", "order_123", Arg.Any<Orders.Models.Order>(), null, null, Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromException(new InvalidOperationException("store down")));

        await Assert.ThrowsAsync<InvalidOperationException>(() => Service(client).UpdateOrderStateAsync(NewOrder()));
    }
}

public class OrderControllerTests
{
    private static Orders.Models.Order NewOrder(string status = "created") => new()
    {
        OrderId = "123",
        PizzaType = "margherita",
        Size = "large",
        Customer = new Orders.Models.Customer { Name = "Ada", Address = "1 Main St", Phone = "555-0100" },
        Status = status
    };

    private readonly Orders.Services.IOrderStateService _state = Substitute.For<Orders.Services.IOrderStateService>();

    private Orders.Controllers.OrderController Controller() =>
        new(_state, NullLogger<Orders.Controllers.OrderController>.Instance);

    [Fact]
    public async Task CreateOrderStoresTheOrderAndReturnsIt()
    {
        var order = NewOrder();
        _state.UpdateOrderStateAsync(order).Returns(order);

        var result = await Controller().CreateOrder(order);

        Assert.Same(order, Assert.IsType<OkObjectResult>(result.Result).Value);
    }

    [Fact]
    public async Task GetOrderReturnsNotFoundForAnUnknownOrder()
    {
        _state.GetOrderAsync("999").Returns((Orders.Models.Order?)null);

        var result = await Controller().GetOrder("999");

        Assert.IsType<NotFoundResult>(result.Result);
    }

    [Fact]
    public async Task GetOrderReturnsTheStoredOrder()
    {
        var order = NewOrder();
        _state.GetOrderAsync("123").Returns(order);

        var result = await Controller().GetOrder("123");

        Assert.Same(order, Assert.IsType<OkObjectResult>(result.Result).Value);
    }

    [Fact]
    public async Task DeleteOrderDeletesAnExistingOrderAndReturnsItsId()
    {
        _state.GetOrderAsync("123").Returns(NewOrder());

        var result = await Controller().DeleteOrder("123");

        Assert.Equal("123", Assert.IsType<OkObjectResult>(result.Result).Value);
        await _state.Received(1).DeleteOrderAsync("123");
    }

    [Fact]
    public async Task DeleteOrderReturnsNotFoundAndDeletesNothingForAnUnknownOrder()
    {
        _state.GetOrderAsync("999").Returns((Orders.Models.Order?)null);

        var result = await Controller().DeleteOrder("999");

        Assert.IsType<NotFoundResult>(result.Result);
        await _state.DidNotReceive().DeleteOrderAsync(Arg.Any<string>());
    }

    [Fact]
    public async Task TheOrdersSubscriptionHandlerStoresTheOrderFromTheCloudEvent()
    {
        var order = NewOrder("cooking_baking");
        _state.UpdateOrderStateAsync(order).Returns(order);

        var result = await Controller().HandleOrderUpdate(
            new Orders.Models.CloudEvent<Orders.Models.Order> { Data = order });

        Assert.IsType<OkResult>(result);
        await _state.Received(1).UpdateOrderStateAsync(order);
    }
}

public class PizzaControllerTests
{
    [Fact]
    public async Task StorefrontControllerProcessesTheOrderThroughTheService()
    {
        var service = Substitute.For<Storefront.Services.IStorefrontService>();
        var order = new Storefront.Models.Order
        {
            OrderId = "123", PizzaType = "margherita", Size = "large",
            Customer = new Storefront.Models.Customer { Name = "Ada", Address = "1 Main St", Phone = "555-0100" }
        };
        service.ProcessOrderAsync(order).Returns(order);

        var result = await new Storefront.Controllers.StorefrontController(
            service, NullLogger<Storefront.Controllers.StorefrontController>.Instance).CreateOrder(order);

        Assert.Same(order, Assert.IsType<OkObjectResult>(result.Result).Value);
    }

    [Fact]
    public async Task CookControllerCooksTheOrderThroughTheService()
    {
        var service = Substitute.For<Kitchen.Services.ICookService>();
        var order = new Kitchen.Models.Order
        {
            OrderId = "123", PizzaType = "margherita", Size = "large",
            Customer = new Kitchen.Models.Customer { Name = "Ada", Address = "1 Main St", Phone = "555-0100" }
        };
        service.CookPizzaAsync(order).Returns(order);

        var result = await new Kitchen.Controllers.CookController(
            service, NullLogger<Kitchen.Controllers.CookController>.Instance).Cook(order);

        Assert.Same(order, Assert.IsType<OkObjectResult>(result.Result).Value);
    }

    [Fact]
    public async Task DeliveryControllerDeliversTheOrderThroughTheService()
    {
        var service = Substitute.For<Delivery.Services.IDeliveryService>();
        var order = new Delivery.Models.Order
        {
            OrderId = "123", PizzaType = "margherita", Size = "large",
            Customer = new Delivery.Models.Customer { Name = "Ada", Address = "1 Main St", Phone = "555-0100" }
        };
        service.DeliverPizzaAsync(order).Returns(order);

        var result = await new Delivery.Controllers.DeliveryController(
            service, NullLogger<Delivery.Controllers.DeliveryController>.Instance).Deliver(order);

        Assert.Same(order, Assert.IsType<OkObjectResult>(result.Result).Value);
    }
}

// The services publish one event per stage and wait between stages. The happy paths of the kitchen
// and delivery services take about 13 seconds each, so only their failure path is covered here,
// plus the storefront happy path (4 seconds).
public class PizzaStatusPublishingTests
{
    private static Func<NSubstitute.Core.CallInfo, Task> Ok => _ => Task.CompletedTask;
    private static Func<NSubstitute.Core.CallInfo, Task> Fail => _ => Task.FromException(new InvalidOperationException("broker down"));

    [Fact]
    public async Task StorefrontPublishesValidatingProcessingAndConfirmedToTheOrdersTopic()
    {
        var client = Substitute.For<DaprClient>();
        var statuses = new List<string>();
        client.PublishEventAsync("pizzapubsub", "orders", Arg.Do<Storefront.Models.Order>(o => statuses.Add(o.Status)), Arg.Any<CancellationToken>())
            .Returns(Ok);
        var order = new Storefront.Models.Order
        {
            OrderId = "123", PizzaType = "margherita", Size = "large",
            Customer = new Storefront.Models.Customer { Name = "Ada", Address = "1 Main St", Phone = "555-0100" }
        };

        var result = await new Storefront.Services.StorefrontService(
            client, NullLogger<Storefront.Services.StorefrontService>.Instance).ProcessOrderAsync(order);

        Assert.Equal(["validating", "processing", "confirmed"], statuses);
        Assert.Equal("confirmed", result.Status);
    }

    [Fact]
    public async Task StorefrontReportsAFailedOrderWhenPublishingFails()
    {
        var client = Substitute.For<DaprClient>();
        var statuses = new List<string>();
        client.PublishEventAsync("pizzapubsub", "orders", Arg.Do<Storefront.Models.Order>(o => statuses.Add(o.Status)), Arg.Any<CancellationToken>())
            .Returns(Fail, Ok);
        var order = new Storefront.Models.Order
        {
            OrderId = "123", PizzaType = "margherita", Size = "large",
            Customer = new Storefront.Models.Customer { Name = "Ada", Address = "1 Main St", Phone = "555-0100" }
        };

        var result = await new Storefront.Services.StorefrontService(
            client, NullLogger<Storefront.Services.StorefrontService>.Instance).ProcessOrderAsync(order);

        Assert.Equal("failed", result.Status);
        Assert.Equal("broker down", result.Error);
        Assert.Equal(["validating", "failed"], statuses);
    }

    [Fact]
    public async Task KitchenReportsCookingFailedWhenPublishingFails()
    {
        var client = Substitute.For<DaprClient>();
        var statuses = new List<string>();
        client.PublishEventAsync("pizzapubsub", "orders", Arg.Do<Kitchen.Models.Order>(o => statuses.Add(o.Status)), Arg.Any<CancellationToken>())
            .Returns(Fail, Ok);
        var order = new Kitchen.Models.Order
        {
            OrderId = "123", PizzaType = "margherita", Size = "large",
            Customer = new Kitchen.Models.Customer { Name = "Ada", Address = "1 Main St", Phone = "555-0100" }
        };

        var result = await new Kitchen.Services.CookService(
            client, NullLogger<Kitchen.Services.CookService>.Instance).CookPizzaAsync(order);

        Assert.Equal("cooking_failed", result.Status);
        Assert.Equal("broker down", result.Error);
        Assert.Equal(["cooking_preparing_ingredients", "cooking_failed"], statuses);
    }

    [Fact]
    public async Task DeliveryReportsDeliveryFailedWhenPublishingFails()
    {
        var client = Substitute.For<DaprClient>();
        var statuses = new List<string>();
        client.PublishEventAsync("pizzapubsub", "orders", Arg.Do<Delivery.Models.Order>(o => statuses.Add(o.Status)), Arg.Any<CancellationToken>())
            .Returns(Fail, Ok);
        var order = new Delivery.Models.Order
        {
            OrderId = "123", PizzaType = "margherita", Size = "large",
            Customer = new Delivery.Models.Customer { Name = "Ada", Address = "1 Main St", Phone = "555-0100" }
        };

        var result = await new Delivery.Services.DeliveryService(
            client, NullLogger<Delivery.Services.DeliveryService>.Instance).DeliverPizzaAsync(order);

        Assert.Equal("delivery_failed", result.Status);
        Assert.Equal("broker down", result.Error);
        Assert.Equal(["delivery_finding_driver", "delivery_failed"], statuses);
    }
}
