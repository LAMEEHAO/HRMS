using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace HQHRMS.Models;

public class Site
{
    [Key] public int SiteId { get; set; }
    [Required, MaxLength(150)] public string Name { get; set; } = string.Empty;
    [MaxLength(30)] public string? Code { get; set; }
    [Required, MaxLength(30)] public string Status { get; set; } = "Active";
    public ICollection<SiteKpiSnapshot> Snapshots { get; set; } = new List<SiteKpiSnapshot>();
    public ICollection<Employee> Employees { get; set; } = new List<Employee>();
}
