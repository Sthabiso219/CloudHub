using System;
using System.Net;

namespace CloudHub.Services
{
    public static class CloudHubWelcomeEmail
    {
        public static string Build(string firstName, string email, string planName, string loginUrl)
        {
            string name = WebUtility.HtmlEncode(string.IsNullOrWhiteSpace(firstName) ? "Customer" : firstName);
            string address = WebUtility.HtmlEncode(email ?? "");
            string plan = WebUtility.HtmlEncode(planName ?? "");
            string url = WebUtility.HtmlEncode(loginUrl ?? "");
            return @"<!doctype html><html lang='en'><head><meta charset='utf-8'><meta name='viewport' content='width=device-width,initial-scale=1'></head>
<body style='margin:0;background:#f3f4f6;font-family:Arial,Helvetica,sans-serif;color:#25292e;'>
<table role='presentation' cellpadding='0' cellspacing='0' width='100%' style='background:#f3f4f6;'><tr><td align='center' style='padding:36px 12px;'>
<table role='presentation' cellpadding='0' cellspacing='0' width='100%' style='max-width:600px;background:#fff;border:1px solid #e5e7eb;'>
<tr><td align='center' style='background:#24282d;padding:38px 20px;'><div style='color:#fff;font-size:31px;font-weight:bold;'>&#9729; CloudHub</div><p style='color:#c6cbd0;font-size:11px;letter-spacing:2px;'>YOUR CLOUD. YOUR POSSIBILITIES.</p></td></tr>
<tr><td style='padding:40px 34px;'><p style='color:#23834a;font-size:12px;font-weight:bold;letter-spacing:1px;'>&#10003; ACCOUNT VERIFIED</p>
<h1 style='color:#20242a;font-size:27px;line-height:1.3;margin:16px 0;'>Welcome to CloudHub, " + name + @"!</h1>
<p style='color:#626b75;font-size:15px;line-height:1.8;'>Your account is ready, your email address has been verified, and your hosting plan is active.</p>
<p style='color:#626b75;font-size:15px;line-height:1.8;'>Everything you need to manage your applications and hosting services is now in one place.</p>
<table role='presentation' width='100%' cellpadding='0' cellspacing='0' style='background:#f6f7f8;margin:26px 0;'>
<tr><td colspan='2' style='padding:18px 16px 10px;font-size:15px;font-weight:bold;'>Your account details</td></tr>
<tr><td style='padding:12px 16px;color:#777;font-size:13px;'>Email</td><td style='padding:12px 16px;color:#222;font-size:13px;word-break:break-word;'>" + address + @"</td></tr>
<tr><td style='padding:12px 16px;color:#777;font-size:13px;'>Hosting plan</td><td style='padding:12px 16px;color:#222;font-size:13px;font-weight:bold;'>" + plan + @"</td></tr>
<tr><td style='padding:12px 16px;color:#777;font-size:13px;'>Account status</td><td style='padding:12px 16px;color:#23834a;font-size:13px;font-weight:bold;'>Active</td></tr></table>
<table role='presentation' width='100%' cellpadding='0' cellspacing='0'><tr><td align='center' bgcolor='#24282d' style='padding:17px 20px;'><a href='" + url + @"' style='color:#fff;text-decoration:none;font-size:15px;font-weight:bold;display:block;'>Access Your CloudHub Account &#8594;</a></td></tr></table>
<p style='text-align:center;color:#7b8189;font-size:12px;margin:18px 0;'>Sign in to explore your dashboard.</p>
<p style='color:#626b75;font-size:14px;line-height:1.8;margin-top:32px;'>Thank you for choosing CloudHub.<br><strong>The CloudHub Team</strong></p></td></tr>
<tr><td align='center' style='background:#f8f9fa;border-top:1px solid #e5e7eb;padding:24px 16px;'><strong>CloudHub</strong><p style='color:#8b9199;font-size:12px;'>&copy; " + DateTime.UtcNow.Year + @" CloudHub. All rights reserved.</p><p style='color:#9ca3af;font-size:11px;'>This is an automated account notification.</p></td></tr>
</table></td></tr></table></body></html>";
        }
    }
}
