
using Microsoft.Owin;
using Owin;

[assembly: OwinStartup(typeof(CloudHub.Startup))]

namespace CloudHub
{
    public partial class Startup
    {
        public void Configuration(IAppBuilder app)
        {
            ConfigureAuth(app);
        }
    }
}
