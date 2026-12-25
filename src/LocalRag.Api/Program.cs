using LocalRag.Api;
using LocalRag.Core;
using LocalRag.Core.Answering;
using LocalRag.Core.Chunking;
using LocalRag.Core.Ollama;
using LocalRag.Core.Storage;
using LocalRag.Core.Web;

var builder = WebApplication.CreateBuilder(args);

// Upload limit is 2 MB. A little more room for the form around the file.
builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = 3 * 1024 * 1024);

var ollamaOptions = new OllamaOptions();
builder.Configuration.GetSection("Ollama").Bind(ollamaOptions);
var paths = AppPaths.From(builder.Configuration);
var chunkerOptions = new ChunkerOptions();

builder.Services.AddSingleton(ollamaOptions);
builder.Services.AddSingleton(paths);
builder.Services.AddSingleton(_ => ollamaOptions.CreateHttpClient());
builder.Services.AddSingleton(sp => new OllamaEmbeddingModel(sp.GetRequiredService<HttpClient>(), ollamaOptions));
builder.Services.AddSingleton<IChatModel>(sp => new OllamaChatModel(sp.GetRequiredService<HttpClient>(), ollamaOptions));
builder.Services.AddSingleton(sp => new AnswerGenerator(sp.GetRequiredService<IChatModel>()));
builder.Services.AddSingleton(sp => new SnapshotHolder(
    new IndexBuilder(
        sp.GetRequiredService<OllamaEmbeddingModel>(),
        IndexSettings.From(ollamaOptions, chunkerOptions),
        new IndexStore(paths.IndexFile),
        new Chunker(chunkerOptions)),
    paths.DocumentsDirectory));

var app = builder.Build();

// 1. Headers that tell the browser to be careful. The page only talks to this server.
app.Use(async (context, next) =>
{
    var headers = context.Response.Headers;
    headers["X-Content-Type-Options"] = "nosniff";
    headers["Referrer-Policy"] = "no-referrer";
    headers["Content-Security-Policy"] =
        "default-src 'self'; script-src 'self' 'unsafe-inline'; style-src 'self' 'unsafe-inline'; " +
        "frame-ancestors 'none'; base-uri 'none'; form-action 'self'";
    await next();
});

// 2. A POST that a web page on another site sent is refused.
app.Use(async (context, next) =>
{
    var method = context.Request.Method;
    var changesSomething = !HttpMethods.IsGet(method) && !HttpMethods.IsHead(method) && !HttpMethods.IsOptions(method);
    if (changesSomething && !OriginCheck.IsAllowed(context.Request.Headers.Origin.ToString(), context.Request.Host.ToString()))
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        await context.Response.WriteAsJsonAsync(new ErrorDto("Requests from another site are not allowed."));
        return;
    }
    await next();
});

app.UseDefaultFiles();
app.UseStaticFiles();
app.MapApi();

// First refresh when the server starts. If Ollama is off and something must be embedded, the server still starts.
var log = app.Services.GetRequiredService<ILogger<SnapshotHolder>>();
try
{
    var first = await app.Services.GetRequiredService<SnapshotHolder>()
        .RefreshAsync(message => log.LogInformation("{Message}", message));
    log.LogInformation("Index {Source}: {Chunks} chunks ({Reason}).", first.Source, first.Snapshot.Chunks.Count, first.Reason);
}
catch (Exception ex) when (ex is OllamaException or DirectoryNotFoundException)
{
    log.LogWarning("The index is not ready: {Message} Fix it, then press 'Update index' or call POST /api/ingest.", ex.Message);
}

app.Run();
