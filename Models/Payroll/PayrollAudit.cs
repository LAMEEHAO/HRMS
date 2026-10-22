using System;

namespace HrmsLogin.Models
{
    public class PayrollAuditLog
    {
        public int Id { get; set; }

        public int PayrollRunId { get; set; }

        public int EmployeeId { get; set; }

        public string EmployeeName { get; set; } = string.Empty;

        public string FieldName { get; set; } = string.Empty;

        public decimal OldValue { get; set; }

        public decimal NewValue { get; set; }

        public string ModifiedBy { get; set; } = string.Empty;

        public DateTime ModifiedAt { get; set; } = DateTime.Now;
    }
}
