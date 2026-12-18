using PdfOmnibus.Studio;
using PdfOmnibus.Studio.Tools;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);
StudioOptions options = builder.Configuration.GetSection("Studio").Get<StudioOptions>() ?? new StudioOptions();
options.FormFonts = FormFonts.Load(options.FallbackFonts);
builder.Services.AddSingleton(options);
builder.Services.AddSingleton(Programs.Find(options));
builder.Services.AddSingleton<ToolCatalog>();
builder.Services.AddProblemDetails();
builder.AddStudioLimits(options);

WebApplication app = builder.Build();
app.UseExceptionHandler();
app.UseSecurityHeaders();
app.UseDefaultFiles();
app.UseStaticFiles();
app.UseRateLimiter();
app.MapStudioApi();
app.Run();

/// <summary>The entry point, visible to the tests' WebApplicationFactory.</summary>
public partial class Program;
