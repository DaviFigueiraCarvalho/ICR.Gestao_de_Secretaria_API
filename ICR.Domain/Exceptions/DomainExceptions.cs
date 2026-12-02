namespace ICR.Domain.Exceptions
{
    /// <summary>O recurso alvo da operação não existe (HTTP 404).</summary>
    public class NotFoundException : Exception
    {
        public NotFoundException(string message) : base(message) { }
    }

    /// <summary>Dado inválido, referência inexistente ou regra de negócio violada (HTTP 400).</summary>
    public class BusinessRuleException : Exception
    {
        public BusinessRuleException(string message) : base(message) { }
    }
}
