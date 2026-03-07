using System.ComponentModel.DataAnnotations;

namespace hobby_web_app.Models;

public class TrainingPlanViewModel
{
    [Range(4, 52, ErrorMessage = "Please enter between 4 and 52 weeks.")]
    [Display(Name = "Weeks Until Race")]
    public int WeeksUntilRace { get; set; } = 12;

    [Required]
    [Display(Name = "Race Distance")]
    public string RaceDistance { get; set; } = "Half Marathon";

    [Required]
    [Display(Name = "Running Experience")]
    public string ExperienceLevel { get; set; } = "Beginner";

    [Required]
    [Display(Name = "Goal Race Time")]
    [RegularExpression(@"^\d{1,2}:\d{2}(:\d{2})?$", ErrorMessage = "Use mm:ss, hh:mm:ss, or h:mm:ss format.")]
    public string GoalTime { get; set; } = "2:00:00";

    public string? PlanSummary { get; set; }
    public List<TrainingWeekPlan> Weeks { get; set; } = new();
}

public class TrainingWeekPlan
{
    public int WeekNumber { get; set; }
    public string Focus { get; set; } = string.Empty;
    public double TotalMileage { get; set; }
    public List<TrainingDayPlan> Days { get; set; } = new();
}

public class TrainingDayPlan
{
    public string Day { get; set; } = string.Empty;
    public string SessionType { get; set; } = string.Empty;
    public double? DistanceMiles { get; set; }
    public string PaceTarget { get; set; } = string.Empty;
}
