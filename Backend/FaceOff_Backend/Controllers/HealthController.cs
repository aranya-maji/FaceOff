using FaceOff_Backend.Services.Ollama;
using Microsoft.AspNetCore.Mvc;

namespace FaceOff_Backend.Controllers;

[ApiController]
[Route("api/health")]
public sealed class HealthController(IOllamaClient ollamaClient) : ControllerBase
{
    [HttpGet]
    public Task<OllamaHealthResult> Get(CancellationToken cancellationToken) =>
        ollamaClient.GetHealthAsync(cancellationToken);
}
