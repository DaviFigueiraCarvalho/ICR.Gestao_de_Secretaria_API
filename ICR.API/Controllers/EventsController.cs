using ICR.Infra;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ICR.API.Controllers
{
    [ApiController]
    public class EventsController : ControllerBase
    {
        private readonly RealtimeHub _hub;
        public EventsController(RealtimeHub hub) => _hub = hub;

        // GET: api/v1/events — Server-Sent Events: uma linha "data: {recurso}" a cada mudança + heartbeat
        [HttpGet("api/v1/events")]
        [Authorize]
        public async Task Stream(CancellationToken ct)
        {
            Response.Headers.ContentType = "text/event-stream";
            Response.Headers.CacheControl = "no-cache";
            Response.Headers["X-Accel-Buffering"] = "no";
            await Response.WriteAsync(": connected\n\n", ct);
            await Response.Body.FlushAsync(ct);

            using var sub = _hub.Subscribe();
            try
            {
                while (!ct.IsCancellationRequested)
                {
                    using var wait = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    wait.CancelAfter(TimeSpan.FromSeconds(25));
                    string? resource = null;
                    try { resource = await sub.Reader.ReadAsync(wait.Token); }
                    catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }

                    await Response.WriteAsync(resource == null ? ": ping\n\n" : $"data: {resource}\n\n", ct);
                    await Response.Body.FlushAsync(ct);
                }
            }
            catch (OperationCanceledException) { /* cliente desconectou */ }
        }
    }
}
