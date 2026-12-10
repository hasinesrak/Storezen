using System.ComponentModel.DataAnnotations;

namespace Storezen.Models;

public class PurchaseItem
{
    public int Id { get; set; }

    [Required]
    public int PurchaseId { get; set; }

    [Required]
    public int ProductId { get; set; }

    [Range(1, int.MaxValue)]
    public int Quantity { get; set; }

    [Range(0, double.MaxValue)]
    public decimal UnitCost { get; set; }

    [Range(0, double.MaxValue)]
    public decimal LineTotal { get; set; }

    public DateOnly? ExpiryDate { get; set; }

    public Purchase? Purchase { get; set; }
    public Product? Product { get; set; }
}
