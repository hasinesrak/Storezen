using System.ComponentModel.DataAnnotations;

namespace Storezen.Models;

public class SaleItem
{
    public int Id { get; set; }

    [Required]
    public int SaleId { get; set; }

    [Required]
    public int ProductId { get; set; }

    public int? BatchId { get; set; }

    [Range(1, int.MaxValue)]
    public int Quantity { get; set; }

    [Range(0, double.MaxValue)]
    public decimal UnitPrice { get; set; }

    [Range(0, double.MaxValue)]
    public decimal CostPrice { get; set; }

    [Range(0, double.MaxValue)]
    public decimal LineTotal { get; set; }

    public Sale? Sale { get; set; }
    public Product? Product { get; set; }
    public StockBatch? Batch { get; set; }

    public decimal LineProfit => (UnitPrice - CostPrice) * Quantity;
}
