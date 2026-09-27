using Microsoft.AspNetCore.Identity;

namespace EcommerceApp.Helpers;

public sealed class ArabicIdentityErrorDescriber : IdentityErrorDescriber
{
    private static IdentityError Error(string code, string message) => new() { Code = code, Description = message };
    public override IdentityError DefaultError() => Error(nameof(DefaultError), "تعذر إتمام العملية. حاول مرة أخرى.");
    public override IdentityError ConcurrencyFailure() => Error(nameof(ConcurrencyFailure), "تغيرت البيانات. أعد تحميل الصفحة وحاول مرة أخرى.");
    public override IdentityError PasswordMismatch() => Error(nameof(PasswordMismatch), "كلمة المرور غير صحيحة.");
    public override IdentityError InvalidToken() => Error(nameof(InvalidToken), "رمز التحقق غير صالح أو انتهت صلاحيته.");
    public override IdentityError LoginAlreadyAssociated() => Error(nameof(LoginAlreadyAssociated), "طريقة تسجيل الدخول مرتبطة بحساب آخر.");
    public override IdentityError InvalidUserName(string? userName) => Error(nameof(InvalidUserName), "اسم المستخدم غير صالح.");
    public override IdentityError InvalidEmail(string? email) => Error(nameof(InvalidEmail), "البريد الإلكتروني غير صالح.");
    public override IdentityError DuplicateUserName(string userName) => Error(nameof(DuplicateUserName), "اسم المستخدم مسجل بالفعل.");
    public override IdentityError DuplicateEmail(string email) => Error(nameof(DuplicateEmail), "البريد الإلكتروني مسجل بالفعل.");
    public override IdentityError InvalidRoleName(string? role) => Error(nameof(InvalidRoleName), "الصلاحية غير صالحة.");
    public override IdentityError DuplicateRoleName(string role) => Error(nameof(DuplicateRoleName), "الصلاحية مسجلة بالفعل.");
    public override IdentityError UserAlreadyHasPassword() => Error(nameof(UserAlreadyHasPassword), "توجد كلمة مرور للحساب بالفعل.");
    public override IdentityError UserLockoutNotEnabled() => Error(nameof(UserLockoutNotEnabled), "إيقاف الحساب غير متاح.");
    public override IdentityError UserAlreadyInRole(string role) => Error(nameof(UserAlreadyInRole), "الحساب يملك هذه الصلاحية بالفعل.");
    public override IdentityError UserNotInRole(string role) => Error(nameof(UserNotInRole), "الحساب لا يملك هذه الصلاحية.");
    public override IdentityError PasswordTooShort(int length) => Error(nameof(PasswordTooShort), $"كلمة المرور يجب ألا تقل عن {length} أحرف.");
    public override IdentityError PasswordRequiresUniqueChars(int uniqueChars) => Error(nameof(PasswordRequiresUniqueChars), $"كلمة المرور يجب أن تحتوي على {uniqueChars} رموز مختلفة على الأقل.");
    public override IdentityError PasswordRequiresNonAlphanumeric() => Error(nameof(PasswordRequiresNonAlphanumeric), "كلمة المرور يجب أن تحتوي على رمز خاص.");
    public override IdentityError PasswordRequiresDigit() => Error(nameof(PasswordRequiresDigit), "كلمة المرور يجب أن تحتوي على رقم.");
    public override IdentityError PasswordRequiresLower() => Error(nameof(PasswordRequiresLower), "كلمة المرور يجب أن تحتوي على حرف لاتيني صغير.");
    public override IdentityError PasswordRequiresUpper() => Error(nameof(PasswordRequiresUpper), "كلمة المرور يجب أن تحتوي على حرف لاتيني كبير.");
    public override IdentityError RecoveryCodeRedemptionFailed() => Error(nameof(RecoveryCodeRedemptionFailed), "رمز الاسترداد غير صالح أو سبق استخدامه.");
}
