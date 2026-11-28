using System.Text.Json;
using FaceOff_Backend.Hubs;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers().AddJsonOptions(options =>
    options.JsonSerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter()));
builder.Services.AddSignalR().AddJsonProtocol(options =>
    options.PayloadSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase);
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddSingleton<FaceOff_Backend.Services.Storage.FileStore>();
builder.Services.AddSingleton<FaceOff_Backend.Logging.CallLogger>();
builder.Services.AddSingleton<FaceOff_Backend.Services.Storage.PlayerMerger>();
builder.Services.AddSingleton(services => new FaceOff_Backend.Services.Validation.SetupValidator(
    services.GetRequiredService<Microsoft.Extensions.Options.IOptions<FaceOff_Backend.Options.LimitsOptions>>().Value));
builder.Services.AddSingleton<FaceOff_Backend.Services.Bracket.BracketBuilder>();
builder.Services.AddScoped<FaceOff_Backend.Services.Orchestration.TournamentCreationService>();
builder.Services.AddSingleton<FaceOff_Backend.Services.Orchestration.TournamentOrchestrator>();
builder.Services.AddSingleton<FaceOff_Backend.Services.Orchestration.TournamentRunner>();
builder.Services.AddHostedService(services => services.GetRequiredService<FaceOff_Backend.Services.Orchestration.TournamentRunner>());

builder.Services.Configure<FaceOff_Backend.Options.OllamaOptions>(
    builder.Configuration.GetSection(FaceOff_Backend.Options.OllamaOptions.SectionName));
builder.Services.Configure<FaceOff_Backend.Options.StorageOptions>(
    builder.Configuration.GetSection(FaceOff_Backend.Options.StorageOptions.SectionName));
builder.Services.Configure<FaceOff_Backend.Options.LimitsOptions>(
    builder.Configuration.GetSection(FaceOff_Backend.Options.LimitsOptions.SectionName));
builder.Services.Configure<FaceOff_Backend.Options.NotesOptions>(
    builder.Configuration.GetSection(FaceOff_Backend.Options.NotesOptions.SectionName));
builder.Services.Configure<FaceOff_Backend.Options.CorsOptions>(
    builder.Configuration.GetSection(FaceOff_Backend.Options.CorsOptions.SectionName));

var corsOptions = builder.Configuration
    .GetSection(FaceOff_Backend.Options.CorsOptions.SectionName)
    .Get<FaceOff_Backend.Options.CorsOptions>() ?? new FaceOff_Backend.Options.CorsOptions();
builder.Services.AddCors(options => options.AddDefaultPolicy(policy =>
    policy.WithOrigins(corsOptions.Origins)
        .AllowAnyHeader()
        .AllowAnyMethod()
        .AllowCredentials()));

builder.Services.AddHttpClient<FaceOff_Backend.Services.Ollama.IOllamaClient, FaceOff_Backend.Services.Ollama.OllamaClient>((services, client) =>
{
    var ollamaOptions = services.GetRequiredService<Microsoft.Extensions.Options.IOptions<FaceOff_Backend.Options.OllamaOptions>>().Value;
    client.BaseAddress = new Uri($"{ollamaOptions.BaseUrl.TrimEnd('/')}/");
    client.Timeout = TimeSpan.FromSeconds(ollamaOptions.TimeoutSeconds);
});

var app = builder.Build();
_ = app.Services.GetRequiredService<FaceOff_Backend.Services.Storage.FileStore>();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseHttpsRedirection();
app.UseRouting();
app.UseCors();
app.UseAuthorization();

app.MapControllers();
app.MapHub<TournamentHub>("/hubs/tournament");

app.Run();
