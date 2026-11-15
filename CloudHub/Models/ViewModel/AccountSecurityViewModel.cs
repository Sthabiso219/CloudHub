
using System.ComponentModel.DataAnnotations;

namespace CloudHub.Models.ViewModels
{
    public class AccountSecurityViewModel
    {
        public string EmailAddress { get; set; }
        public bool HasLocalPassword { get; set; }
        public bool IsGoogleConnected { get; set; }
        public string GoogleEmail { get; set; }
    }

    public class CreatePasswordViewModel
    {
        [Required]
        [StringLength(100, MinimumLength = 12)]
        [DataType(DataType.Password)]
        [Display(Name = "New password")]
        public string NewPassword { get; set; }

        [Required]
        [DataType(DataType.Password)]
        [Compare("NewPassword")]
        [Display(Name = "Confirm password")]
        public string ConfirmPassword { get; set; }
    }

    public class ChangePasswordViewModel
    {
        [Required]
        [DataType(DataType.Password)]
        [Display(Name = "Current password")]
        public string CurrentPassword { get; set; }

        [Required]
        [StringLength(100, MinimumLength = 12)]
        [DataType(DataType.Password)]
        [Display(Name = "New password")]
        public string NewPassword { get; set; }

        [Required]
        [DataType(DataType.Password)]
        [Compare("NewPassword")]
        [Display(Name = "Confirm password")]
        public string ConfirmPassword { get; set; }
    }

    public class VerifyPasswordSetupViewModel
    {
        [Required]
        [RegularExpression(@"^[0-9]{6}$",
            ErrorMessage = "Enter a valid six-digit code.")]
        [Display(Name = "Verification code")]
        public string Code { get; set; }
    }
}
