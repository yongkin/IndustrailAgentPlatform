using Agent.Providers.Llm;
using Agent.Runtime.Agents;
using Agent.Runtime.Conversations;
using Agent.Runtime.FaultAnalysis;
using Agent.Tools;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.

builder.Services.AddControllers();
// Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
builder.Services.AddOpenApi();
builder.Services.AddLlmClient(builder.Configuration);
builder.Services.AddConversationManager(builder.Configuration);
builder.Services.AddDatabaseTools(builder.Configuration);
builder.Services.AddAgentRuntime();
builder.Services.AddFaultAnalysisAgent();

var app = builder.Build();

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseHttpsRedirection();

app.UseAuthorization();

app.MapControllers();

app.Run();
