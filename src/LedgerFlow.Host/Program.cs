using LedgerFlow.Orders;
using LedgerFlow.Payments;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOrdersModule(builder.Configuration);
builder.Services.AddPaymentsModule(builder.Configuration);
builder.Services.AddProblemDetails();

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();

// Lets the idempotency filter read a request body again after model binding has consumed it.
// Cheap: the body is only copied to a buffer when something reads it.
app.Use((context, next) =>
{
    context.Request.EnableBuffering();
    return next(context);
});

app.MapGet("/", () => "LedgerFlow is running");
app.MapOrdersEndpoints();
app.MapPaymentsEndpoints();

app.Run();

public partial class Program;