
using System.ComponentModel.DataAnnotations;

namespace CloudHub.Models.ViewModels
{
    public class VerifyOtpViewModel
    {
        [Required]
        [EmailAddress]
        [Display(Name = "Email address")]
        public string EmailAddress { get; set; }

        [Required(ErrorMessage = "Enter your verification code.")]
        [RegularExpression(
            @"^[0-9]{6}$",
            ErrorMessage = "Enter a valid six-digit code.")]
        [Display(Name = "Verification code")]
        public string Code { get; set; }
    }
}
