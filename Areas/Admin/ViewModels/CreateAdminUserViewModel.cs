using System.ComponentModel.DataAnnotations;

namespace EcommerceApp.Areas.Admin.ViewModels
{
    public class CreateAdminUserViewModel
    {
        [Required, RegularExpression("^(Admin|OperationsAdmin|OrderOperations)$", ErrorMessage = "اختر صلاحية متاحة.")]
        public string Role { get; set; } = EcommerceApp.Helpers.AppRoles.OperationsAdmin;

        [Required]
        [MaxLength(100)]
        [Display(Name = "الاسم الكامل")]
        public string FullName { get; set; } = string.Empty;

        [Required]
        [EmailAddress]
        public string Email { get; set; } = string.Empty;

        [Required]
        [DataType(DataType.Password)]
        [StringLength(100, MinimumLength = 8)]
        public string Password { get; set; } = string.Empty;

        [DataType(DataType.Password)]
        [Display(Name = "تأكيد كلمة المرور")]
        [Compare("Password", ErrorMessage = "كلمة المرور وتأكيدها غير متطابقين.")]
        public string ConfirmPassword { get; set; } = string.Empty;
    }
}
