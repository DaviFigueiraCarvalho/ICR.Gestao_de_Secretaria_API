using ICR.Domain.Exceptions;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace ICR.API
{
    /// <summary>Traduz exceções de domínio em 404/400; qualquer outra segue para o handler genérico (/error).</summary>
    public class DomainExceptionHandler : IExceptionHandler
    {
        public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken ct)
        {
            var status = exception switch
            {
                NotFoundException => StatusCodes.Status404NotFound,
                BusinessRuleException => StatusCodes.Status400BadRequest,
                _ => 0
            };
            if (status == 0) return false;

            context.Response.StatusCode = status;
            await context.Response.WriteAsJsonAsync(new ProblemDetails
            {
                Status = status,
                Title = status == 404 ? "Não encontrado" : "Requisição inválida",
                Detail = exception.Message,
                Extensions = { ["message"] = exception.Message } // o front lê "message" ou "detail"
            }, ct);
            return true;
        }
    }
}
