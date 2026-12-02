using Microsoft.AspNetCore.Mvc.Filters;

namespace ICR.API
{
    /// <summary>Normaliza a paginação em um único lugar: página &lt; 1 vira 1 e tamanho &lt; 1 vira 50.</summary>
    public class PagingFilter : IActionFilter
    {
        public void OnActionExecuting(ActionExecutingContext context)
        {
            foreach (var key in new[] { "page", "pageNumber" })
                if (context.ActionArguments.TryGetValue(key, out var p) && p is int page && page < 1)
                    context.ActionArguments[key] = 1;

            if (context.ActionArguments.TryGetValue("pageQuantity", out var q) && q is int size && size < 1)
                context.ActionArguments["pageQuantity"] = 50;
        }

        public void OnActionExecuted(ActionExecutedContext context) { }
    }
}
