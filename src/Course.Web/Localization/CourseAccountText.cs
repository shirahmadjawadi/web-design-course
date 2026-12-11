using UniversityLoanFund.Application.Accounts;
using UniversityLoanFund.Domain.Accounts;

namespace UniversityLoanFund.Web.Localization;

public static class CourseAccountText
{
    public static string Role(string role) => role switch
    {
        CourseRoles.SuperAdmin => "مدیرکل", CourseRoles.FundAdmin => "مدیر صندوق",
        CourseRoles.FinancialAdmin => "مدیر مالی", _ => "عضو"
    };
    public static string Message(AccountResult code) => code switch
    {
        AccountResult.Saved => "عملیات انجام شد.",
        AccountResult.InvalidLogin => "ورود انجام نشد. اطلاعات حساب نمونه را بررسی کنید.",
        AccountResult.Forbidden => "اجازهٔ انجام این عملیات را ندارید.",
        AccountResult.InvalidPassword => "رمز واردشده را بررسی کنید. رمز جدید باید ۶ تا ۱۰۰ نویسه، متفاوت از نام کاربری و با تکرار آن یکسان باشد.",
        AccountResult.AcceptanceRequired => "ابتدا پذیرش مقررات را تأیید کنید.",
        AccountResult.Conflict => "اطلاعات تغییر کرده است؛ فهرست را تازه و دوباره تلاش کنید.",
        AccountResult.RoleOccupied => "این نقش مدیریتی دارنده دارد. ابتدا نقش حساب قبلی را تغییر دهید؛ غیرفعال‌کردن حساب نقش را آزاد نمی‌کند.",
        AccountResult.DuplicateUserName => "نام کاربری تکراری است.",
        _ => "اطلاعات واردشده معتبر نیست."
    };
    public static string Event(string kind) => kind switch
    {
        "SignedIn" => "ورود", "SignedOut" => "خروج", "DocumentsAccepted" => "پذیرش مقررات",
        "PasswordChanged" => "تغییر رمز", "PasswordReset" => "بازنشانی رمز", "AccountUpdated" => "تغییر حساب",
        "AccountCreated" => "ایجاد حساب", "RegistrationSettingChanged" => "تغییر تنظیم ثبت عضو", _ => "رویداد حساب"
    };
}
