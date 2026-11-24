using MantaRays_API.Interfaces;
using MantaRays_API.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddOpenApi();

// One named HttpClient per upstream API configured under "APIs:<Name>" (Uri, UserAgent, optional Token).
foreach (var apiConfig in builder.Configuration.GetSection("APIs").GetChildren())
{
    var uri = apiConfig.GetValue<string>("Uri");
    if (string.IsNullOrEmpty(uri)) continue; // e.g. entries that only hold a UserAgent
    var userAgent = apiConfig.GetValue<string>("UserAgent");
    var token = apiConfig.GetValue<string>("Token");
    builder.Services.AddHttpClient(apiConfig.Key, client =>
    {
        client.BaseAddress = new Uri(uri!);
        if (!string.IsNullOrEmpty(userAgent))
            client.DefaultRequestHeaders.Add("User-Agent", userAgent);
        if (!string.IsNullOrEmpty(token))
            client.DefaultRequestHeaders.Add("Authorization", $"Bearer {token}");
    });
}

builder.Services.AddMemoryCache();
builder.Services.AddScoped<IForecastAPIService, ForecastAPIService>();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseHttpsRedirection();
app.UseAuthorization();
app.MapControllers();

app.Run();
