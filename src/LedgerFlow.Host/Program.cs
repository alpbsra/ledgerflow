using LedgerFlow.Orders;
using LedgerFlow.Payments;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOrdersModule(builder.Configuration);
builder.Services.AddPaymentsModule(builder.Configuration);
builder.Services.AddProblemDetails();

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();

app.MapGet("/", () => "LedgerFlow is running");
app.MapOrdersEndpoints();
app.MapPaymentsEndpoints();

app.Run();

public partial class Program;