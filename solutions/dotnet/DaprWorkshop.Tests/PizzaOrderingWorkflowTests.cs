using Dapr.Workflow;
using NSubstitute;
using PizzaWorkflow.Activities;
using PizzaWorkflow.Models;
using PizzaWorkflow.Workflows;

namespace DaprWorkshop.Tests;

public class PizzaOrderingWorkflowTests
{
    private static Order NewOrder() => new()
    {
        OrderId = "123",
        PizzaType = "margherita",
        Size = "large",
        Customer = new Customer { Name = "Ada", Address = "1 Main St", Phone = "555-0100" }
    };

    // Each activity answers with a copy of its input that carries the status the next step expects.
    private static WorkflowContext Context(bool approved = true, string? failAtActivity = null)
    {
        var context = Substitute.For<WorkflowContext>();

        Activity(context, nameof(StorefrontActivity), "confirmed", failAtActivity);
        Activity(context, nameof(CookingActivity), "cooked", failAtActivity);
        Activity(context, nameof(ValidationActivity), "pending_validation", failAtActivity);
        Activity(context, nameof(DeliveryActivity), "delivered", failAtActivity);

        context.WaitForExternalEventAsync<ValidationRequest>("ValidationComplete")
            .Returns(Task.FromResult(new ValidationRequest { OrderId = "123", Approved = approved }));
        return context;
    }

    private static void Activity(WorkflowContext context, string name, string status, string? failAt) =>
        context.CallActivityAsync<Order>(name, Arg.Any<object?>(), Arg.Any<WorkflowTaskOptions?>())
            .Returns(call =>
            {
                var input = (Order)call.ArgAt<object?>(1)!;
                var result = new Order
                {
                    OrderId = input.OrderId,
                    PizzaType = input.PizzaType,
                    Size = input.Size,
                    Customer = input.Customer,
                    Status = failAt == name ? "failed" : status,
                    Error = failAt == name ? "boom" : null
                };
                return Task.FromResult(result);
            });

    private static List<(string Name, Order Input)> Activities(WorkflowContext context) =>
        context.ReceivedCalls()
            .Where(c => c.GetMethodInfo().Name == nameof(WorkflowContext.CallActivityAsync))
            .Select(c => ((string)c.GetArguments()[0]!, (Order)c.GetArguments()[1]!))
            .ToList();

    [Fact]
    public async Task CallsTheFourActivitiesInOrderAndWaitsForTheValidationEvent()
    {
        var context = Context();

        var result = await new PizzaOrderingWorkflow().RunAsync(context, NewOrder());

        var activities = Activities(context);
        Assert.Equal(
            ["StorefrontActivity", "CookingActivity", "ValidationActivity", "DeliveryActivity"],
            activities.Select(a => a.Name));
        Assert.All(activities, a => Assert.Equal("123", a.Input.OrderId));
        await context.Received(1).WaitForExternalEventAsync<ValidationRequest>("ValidationComplete");
        Assert.Equal("completed", result.Status);
        Assert.Null(result.Error);
    }

    [Fact]
    public async Task PassesTheStatusOfEachStepOnToTheNextOne()
    {
        var context = Context();
        var statusesSeen = new List<string>();
        context.CallActivityAsync<Order>(Arg.Any<string>(), Arg.Any<object?>(), Arg.Any<WorkflowTaskOptions?>())
            .Returns(call =>
            {
                var input = (Order)call.ArgAt<object?>(1)!;
                statusesSeen.Add($"{call.ArgAt<string>(0)}:{input.Status}");
                var status = call.ArgAt<string>(0) switch
                {
                    "StorefrontActivity" => "confirmed",
                    "CookingActivity" => "cooked",
                    "ValidationActivity" => "pending_validation",
                    _ => "delivered"
                };
                return Task.FromResult(new Order
                {
                    OrderId = input.OrderId,
                    PizzaType = input.PizzaType,
                    Size = input.Size,
                    Customer = input.Customer,
                    Status = status
                });
            });

        await new PizzaOrderingWorkflow().RunAsync(context, NewOrder());

        Assert.Equal(
            [
                "StorefrontActivity:created",
                "CookingActivity:confirmed",
                "ValidationActivity:waiting_for_validation",
                "DeliveryActivity:waiting_for_validation"
            ],
            statusesSeen);
    }

    [Fact]
    public async Task ReturnsAFailedOrderAndStopsWhenTheStorefrontDoesNotConfirm()
    {
        var context = Context(failAtActivity: nameof(StorefrontActivity));

        var result = await new PizzaOrderingWorkflow().RunAsync(context, NewOrder());

        Assert.Equal(["StorefrontActivity"], Activities(context).Select(a => a.Name));
        Assert.Equal("failed", result.Status);
        Assert.Equal("Order failed: boom", result.Error);
    }

    [Fact]
    public async Task ReturnsAFailedOrderAndSkipsDeliveryWhenTheKitchenFails()
    {
        var context = Context(failAtActivity: nameof(CookingActivity));

        var result = await new PizzaOrderingWorkflow().RunAsync(context, NewOrder());

        Assert.Equal(["StorefrontActivity", "CookingActivity"], Activities(context).Select(a => a.Name));
        Assert.Equal("failed", result.Status);
        Assert.Equal("Cooking failed: boom", result.Error);
    }

    [Fact]
    public async Task ReturnsAFailedOrderAndSkipsDeliveryWhenValidationIsRejected()
    {
        var context = Context(approved: false);

        var result = await new PizzaOrderingWorkflow().RunAsync(context, NewOrder());

        Assert.DoesNotContain(Activities(context), a => a.Name == nameof(DeliveryActivity));
        Assert.Equal("failed", result.Status);
        Assert.Equal("Pizza validation failed - need to remake", result.Error);
    }

    [Fact]
    public async Task ReturnsAFailedOrderWhenDeliveryDoesNotDeliver()
    {
        var context = Context(failAtActivity: nameof(DeliveryActivity));

        var result = await new PizzaOrderingWorkflow().RunAsync(context, NewOrder());

        Assert.Equal(4, Activities(context).Count);
        Assert.Equal("failed", result.Status);
        Assert.Equal("Delivery failed: boom", result.Error);
    }
}
