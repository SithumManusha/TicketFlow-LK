using Serilog;
using TicketFlow.Api.Middleware;
using TicketFlow.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

// Serilog replaces the default logger. Its settings (levels, sinks such as Console)
// are read from the "Serilog" section of appsettings.json.
builder.Host.UseSerilog((context, loggerConfiguration) =>
    loggerConfiguration.ReadFrom.Configuration(context.Configuration));

// Add services to the container.

// Infrastructure layer: EF Core + PostgreSQL (see TicketFlow.Infrastructure/DependencyInjection.cs).
builder.Services.AddInfrastructure(builder.Configuration);

// Global error handling: ProblemDetails gives a standard JSON error format,
// and GlobalExceptionHandler turns unhandled exceptions into a safe 500 response.
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();

builder.Services.AddControllers();
// Learn more about configuring Swagger/OpenAPI at https://aka.ms/aspnetcore/swashbuckle
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

var app = builder.Build();

// Configure the HTTP request pipeline.

// Must be first so it catches exceptions from everything registered after it.
app.UseExceptionHandler();

// Writes one tidy log line per HTTP request (method, path, status code, duration).
app.UseSerilogRequestLogging();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseHttpsRedirection();

app.UseAuthorization();

app.MapControllers();

app.Run();
