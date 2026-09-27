using System.ComponentModel.DataAnnotations;
using EcommerceApp.Models;

namespace EcommerceApp.ViewModels;

public sealed class StudentSubmissionInput
{
    [Required, MaxLength(100)] public string StudentNumber { get; set; } = "";
    [Required] public IFormFile Document { get; set; } = null!;
}
public sealed class StudentPage
{
    public StudentIdentity? Identity { get; set; }
    public List<StudentVerificationApplication> Applications { get; set; } = [];
    public int Reserved { get; set; }
    public int Consumed { get; set; }
    public int Remaining => Math.Max(0, 10 - Reserved - Consumed);
}
public sealed record StudentReviewPage(StudentVerificationApplication Application, string? Number, StudentIdentity? Identity = null, int Reserved = 0, int Consumed = 0);
