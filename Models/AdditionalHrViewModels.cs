using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Http;

namespace SecureHRM.Models
{
    public class DepartmentManageViewModel
    {
        public int Id { get; set; }

        [Required(ErrorMessage = "Vui lòng nhập tên phòng ban.")]
        [StringLength(150)]
        [Display(Name = "Tên phòng ban")]
        public string Name { get; set; } = string.Empty;
    }

    public class HolidayManageViewModel
    {
        public int Id { get; set; }

        [Required(ErrorMessage = "Vui lòng nhập tên ngày lễ.")]
        [StringLength(150)]
        [Display(Name = "Tên ngày lễ")]
        public string Name { get; set; } = string.Empty;

        [Required(ErrorMessage = "Vui lòng chọn ngày.")]
        [DataType(DataType.Date)]
        [Display(Name = "Ngày nghỉ")]
        public DateTime Date { get; set; } = DateTime.Today;

        [Display(Name = "Hưởng lương")]
        public bool IsPaidLeave { get; set; } = true;
    }

    public class LeaveRequestCreateViewModel
    {
        [Required(ErrorMessage = "Vui lòng chọn ngày bắt đầu.")]
        [DataType(DataType.Date)]
        [Display(Name = "Từ ngày")]
        public DateTime FromDate { get; set; } = DateTime.Today;

        [Required(ErrorMessage = "Vui lòng chọn ngày kết thúc.")]
        [DataType(DataType.Date)]
        [Display(Name = "Đến ngày")]
        public DateTime ToDate { get; set; } = DateTime.Today;

        [Required(ErrorMessage = "Vui lòng chọn loại nghỉ phép.")]
        [StringLength(50)]
        [Display(Name = "Loại nghỉ")]
        public string LeaveType { get; set; } = "Annual";

        [StringLength(1000)]
        [Display(Name = "Lý do")]
        public string? Reason { get; set; }
    }

    public class LeaveRequestPageViewModel
    {
        public LeaveRequestCreateViewModel Form { get; set; } = new();
        public List<LeaveRequestListItemViewModel> Items { get; set; } = new();
        public bool CanApprove { get; set; }
        public int PendingCount => Items.Count(x => x.Status == "Pending");
    }

    public class LeaveRequestListItemViewModel
    {
        public int Id { get; set; }
        public string EmployeeName { get; set; } = string.Empty;
        public string DepartmentName { get; set; } = string.Empty;
        public DateTime FromDate { get; set; }
        public DateTime ToDate { get; set; }
        public string LeaveType { get; set; } = string.Empty;
        public string? Reason { get; set; }
        public string Status { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; }
        public int TotalDays => (ToDate.Date - FromDate.Date).Days + 1;
    }

    public class AttendanceRequestCreateViewModel
    {
        [Required]
        [Display(Name = "Loại đơn")]
        public string RequestType { get; set; } = "Overtime";

        [Required]
        [DataType(DataType.Date)]
        [Display(Name = "Ngày áp dụng")]
        public DateTime RequestDate { get; set; } = DateTime.Today;

        [Range(0.5, 24)]
        [Display(Name = "Số giờ")]
        public decimal Hours { get; set; } = 1;

        [Display(Name = "Lý do")]
        [StringLength(1000)]
        public string? Reason { get; set; }

        [Display(Name = "Tính lương")]
        public bool IsPaid { get; set; } = true;
    }

    public class AttendanceRequestItemViewModel
    {
        public int Id { get; set; }
        public string EmployeeName { get; set; } = string.Empty;
        public string DepartmentName { get; set; } = string.Empty;
        public string RequestType { get; set; } = string.Empty;
        public DateTime RequestDate { get; set; }
        public decimal Hours { get; set; }
        public bool IsPaid { get; set; }
        public string? Reason { get; set; }
        public string Status { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; }
    }

    public class AttendanceRequestPageViewModel
    {
        public AttendanceRequestCreateViewModel Form { get; set; } = new();
        public List<AttendanceRequestItemViewModel> Items { get; set; } = new();
        public bool CanApprove { get; set; }
    }

    public class PositionManageViewModel
    {
        public int Id { get; set; }

        [Required]
        [StringLength(150)]
        [Display(Name = "Tên chức vụ")]
        public string Name { get; set; } = string.Empty;

        [Display(Name = "Phòng ban")]
        public int? DepartmentId { get; set; }

        [StringLength(500)]
        [Display(Name = "Mô tả")]
        public string? Description { get; set; }
    }

    public class EmployeeProfileManageViewModel
    {
        public int UserId { get; set; }
        public int? EmployeeId { get; set; }
        public string EmployeeCode { get; set; } = string.Empty;
        public string FullName { get; set; } = string.Empty;
        public int DepartmentId { get; set; }
        public int? PositionId { get; set; }
        public int? ManagerId { get; set; }
        public string? ContractType { get; set; }
        public DateTime? ContractStartDate { get; set; }
        public DateTime? ContractEndDate { get; set; }
        public string? Qualification { get; set; }
        public string? WorkHistory { get; set; }
        public string? NationalId { get; set; }
        public string? AvatarPath { get; set; }
        public IFormFile? AvatarFile { get; set; }
        public bool RemoveAvatar { get; set; }
    }

    public class SecureDocumentUploadViewModel
    {
        [Required]
        public int EmployeeId { get; set; }

        [Required]
        [Display(Name = "Loại tài liệu")]
        public string Category { get; set; } = "Contract";

        [Required]
        [Display(Name = "Tệp bảo mật")]
        public IFormFile File { get; set; } = null!;
    }

    public class PayrollFormulaViewModel
    {
        public int Id { get; set; }
        public string Name { get; set; } = "Cấu hình mặc định";
        public decimal StandardWorkDays { get; set; } = 26;
        public decimal LunchAllowance { get; set; }
        public decimal FuelAllowance { get; set; }
        public decimal AttendanceBonus { get; set; }
        public decimal OvertimeRate { get; set; } = 1.5m;
        public decimal BhxhRate { get; set; }
        public decimal BhytRate { get; set; }
        public decimal BhtnRate { get; set; }
        public decimal PitRate { get; set; }
        public bool IsDefault { get; set; } = true;
    }


    public class NotificationCreateViewModel
    {
        [Required(ErrorMessage = "Vui lòng nhập tiêu đề thông báo.")]
        [StringLength(200)]
        [Display(Name = "Tiêu đề")]
        public string Title { get; set; } = string.Empty;

        [Required(ErrorMessage = "Vui lòng nhập nội dung thông báo.")]
        [StringLength(2000)]
        [Display(Name = "Nội dung")]
        public string Message { get; set; } = string.Empty;

        [Display(Name = "Nhóm nhận")]
        public string AudienceRole { get; set; } = "All";
    }

    public class NotificationPageViewModel
    {
        public NotificationCreateViewModel Form { get; set; } = new();
        public List<Notification> Items { get; set; } = new();
    }


    public class ContractManagementPageViewModel
    {
        public ContractUploadViewModel Form { get; set; } = new();
        public List<ContractListItemViewModel> Items { get; set; } = new();
        public int FixedTermCount { get; set; }
        public int IndefiniteCount { get; set; }
        public int ExpiringSoonCount { get; set; }
    }

    public class ContractListItemViewModel
    {
        public int EmployeeId { get; set; }
        public int? UserId { get; set; }
        public string EmployeeName { get; set; } = string.Empty;
        public string? DepartmentName { get; set; }
        public string? ContractType { get; set; }
        public DateTime? ContractStartDate { get; set; }
        public DateTime? ContractEndDate { get; set; }
        public bool HasAttachment { get; set; }
        public int? DocumentId { get; set; }
        public string? DocumentName { get; set; }
        public string Status
        {
            get
            {
                if (ContractStartDate == null && ContractEndDate == null && string.IsNullOrWhiteSpace(ContractType)) return "Chưa cấu hình";
                if (ContractEndDate.HasValue && ContractEndDate.Value.Date < DateTime.Today) return "Hết hạn";
                if (ContractEndDate.HasValue && ContractEndDate.Value.Date <= DateTime.Today.AddDays(30)) return "Sắp hết hạn";
                return "Hiệu lực";
            }
        }
    }

    public class ContractUploadViewModel
    {
        [Required]
        [Display(Name = "Nhân viên")]
        public int EmployeeId { get; set; }

        [Required]
        [StringLength(50)]
        [Display(Name = "Loại hợp đồng")]
        public string ContractType { get; set; } = "Thử việc";

        [Required]
        [DataType(DataType.Date)]
        [Display(Name = "Ngày hiệu lực")]
        public DateTime StartDate { get; set; } = DateTime.Today;

        [DataType(DataType.Date)]
        [Display(Name = "Ngày hết hạn")]
        public DateTime? EndDate { get; set; }

        [Display(Name = "Tệp đính kèm")]
        public IFormFile? ContractFile { get; set; }
    }

}
