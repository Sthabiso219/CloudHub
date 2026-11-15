
using System.ComponentModel.DataAnnotations;

namespace CloudHub.Models.ViewModels
{
    public class GoogleRegisterViewModel
    {
        [Required(ErrorMessage = "Enter your first name.")]
        [StringLength(50)]
        [Display(Name = "First name")]
        public string FirstName { get; set; }

        [Required(ErrorMessage = "Enter your last name.")]
        [StringLength(50)]
        [Display(Name = "Last name")]
        public string LastName { get; set; }

        [Required(ErrorMessage = "Enter your phone number.")]
        [StringLength(30)]
        [Display(Name = "Phone number")]
        public string PhoneNumber { get; set; }

        [Required(ErrorMessage = "Choose your account type.")]
        [Display(Name = "Account type")]
        public string AccountType { get; set; }

        [StringLength(100)]
        [Display(Name = "Organisation name")]
        public string OrganisationName { get; set; }

        [Required(ErrorMessage = "Choose a hosting plan.")]
        [Display(Name = "Hosting plan")]
        public int? SelectedPlanId { get; set; }

        [Range(typeof(bool), "true", "true",
            ErrorMessage = "You must accept the Terms and Privacy Policy.")]
        public bool AcceptTerms { get; set; }
    }
}
