
namespace CloudHub.Models.ViewModels
{
    public class GoogleLoginResultViewModel
    {
        public string DisplayName { get; set; }

        public string EmailAddress { get; set; }

        public string Provider { get; set; }

        public bool AuthenticationSuccessful { get; set; }
    }
}
