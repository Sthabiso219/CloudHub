
using System.ComponentModel.DataAnnotations;

namespace CloudHub.Models.ViewModels
{
    public class ContinueRegistrationViewModel
    {
        [Required]
        [EmailAddress]
        [Display(Name = "Email address")]
        public string EmailAddress { get; set; }
    }
}
