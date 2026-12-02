using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text;

namespace ICR.Application.DTOs
{
    public class RepassDTO
    {
        public long ChurchId { get; set; }
        public long Reference { get; set; }
        public decimal Amount { get; set; }

    }
    public class RepassResponseDTO
    {
        public long Id { get; set; }
        public long ChurchId { get; set; }
        public string? ChurchName { get; set; }
        public string? FederationName { get; set; }
        public long Reference { get; set; }
        public string? ReferenceName { get; set; }
        public decimal Amount { get; set; }
        public string ResultMessage { get; set; } = string.Empty;

    }
    public class RepassUpdateDTO
    {
        public long? ChurchId { get; set; }
        public long? Reference { get; set; }
        public decimal? Amount { get; set; }

    }

    public class RepassSummaryDTO
    {
        public long ReferenceId { get; set; }
        public int ChurchesUpToDate { get; set; }
        public int PendingChurches { get; set; }
        public decimal TotalRepassed { get; set; }
    }
}
