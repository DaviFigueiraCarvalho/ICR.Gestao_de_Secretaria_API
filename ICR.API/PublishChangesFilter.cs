using ICR.Infra;
using Microsoft.AspNetCore.Mvc.Filters;

namespace ICR.API
{
    /// <summary>Depois de qualquer POST/PUT/PATCH/DELETE bem-sucedido, avisa as telas abertas de que o recurso mudou.</summary>
    public class PublishChangesFilter : IResultFilter
    {
        private static readonly HashSet<string> Ignored = new() { "auth", "mercadopago", "events" };
        private readonly RealtimeHub _hub;
        public PublishChangesFilter(RealtimeHub hub) => _hub = hub;

        public void OnResultExecuting(ResultExecutingContext context) { }

        public void OnResultExecuted(ResultExecutedContext context)
        {
            var http = context.HttpContext;
            if (HttpMethods.IsGet(http.Request.Method) || context.Exception != null || http.Response.StatusCode is < 200 or >= 300) return;

            // "api/repasses/references" -> "repasses"; "api/v1/auth" -> "auth"
            var parts = context.ActionDescriptor.AttributeRouteInfo?.Template?.Split('/') ?? Array.Empty<string>();
            var resource = parts.FirstOrDefault(p => p is not ("api" or "v1"));
            if (string.IsNullOrEmpty(resource) || Ignored.Contains(resource)) return;

            // pagar pela calculadora cria repasse
            if (resource == "calculadora") _hub.Publish("calculadora", "repasses");
            else _hub.Publish(resource);
        }
    }
}
