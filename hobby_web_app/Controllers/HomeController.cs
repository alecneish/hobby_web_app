using System.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using hobby_web_app.Models;

namespace hobby_web_app.Controllers;

public class HomeController : Controller
{
    private readonly ILogger<HomeController> _logger;

    public HomeController(ILogger<HomeController> logger)
    {
        _logger = logger;
    }

    public IActionResult Index()
    {
        return View();
    }

    public IActionResult Privacy()
    {
        return View();
    }

    public IActionResult Calculator()
    {
        return View(new TrainingPlanViewModel());
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public IActionResult Calculator(TrainingPlanViewModel model)
    {
        if (!TryParseGoalTime(model.GoalTime, out var goalTime))
        {
            ModelState.AddModelError(nameof(model.GoalTime), "Goal time format is invalid. Use mm:ss, hh:mm:ss, or h:mm:ss.");
        }

        if (!ModelState.IsValid)
        {
            return View(model);
        }

        model.Weeks = BuildTrainingPlan(model.WeeksUntilRace, model.RaceDistance, model.ExperienceLevel, goalTime);

        var raceMiles = GetRaceMiles(model.RaceDistance);
        var racePace = goalTime.TotalMinutes / raceMiles;
        model.PlanSummary =
            $"{model.RaceDistance} plan for {model.WeeksUntilRace} weeks | Goal time: {goalTime:h\\:mm\\:ss} | Goal pace: {FormatPace(racePace)} / mile";

        return View(model);
    }

    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error()
    {
        return View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });
    }

    private static List<TrainingWeekPlan> BuildTrainingPlan(int weeksUntilRace, string raceDistance, string experienceLevel, TimeSpan goalTime)
    {
        var raceMiles = GetRaceMiles(raceDistance);
        var racePace = goalTime.TotalMinutes / raceMiles;

        var startMileage = GetStartingMileage(raceDistance, experienceLevel);
        var peakMileage = GetPeakMileage(raceDistance, experienceLevel);
        var peakLongRun = GetPeakLongRun(raceDistance, experienceLevel);

        var plan = new List<TrainingWeekPlan>();

        for (var week = 1; week <= weeksUntilRace; week++)
        {
            var weekMileage = CalculateWeeklyMileage(week, weeksUntilRace, startMileage, peakMileage);
            var longRunMiles = CalculateLongRun(weekMileage, peakMileage, peakLongRun);
            var focus = GetWeekFocus(week, weeksUntilRace);
            var days = BuildWeekDays(week, weekMileage, longRunMiles, experienceLevel, racePace);

            plan.Add(new TrainingWeekPlan
            {
                WeekNumber = week,
                Focus = focus,
                TotalMileage = weekMileage,
                Days = days
            });
        }

        return plan;
    }

    private static List<TrainingDayPlan> BuildWeekDays(int weekNumber, double totalMileage, double longRunMileage, string experienceLevel, double racePace)
    {
        var isBeginner = experienceLevel == "Beginner";
        var isIntermediate = experienceLevel == "Intermediate";
        var template = GetTemplateForExperience(experienceLevel);

        var qualityShare = isBeginner ? 0.18 : (isIntermediate ? 0.28 : 0.32);
        var qualityTotal = RoundToTenth(totalMileage * qualityShare);
        var easyTotal = RoundToTenth(totalMileage - longRunMileage - qualityTotal);

        if (easyTotal < 0)
        {
            qualityTotal = RoundToTenth(Math.Max(0, qualityTotal + easyTotal));
            easyTotal = 0;
        }

        var qualityRuns = template.Count(d => d.Kind == "Quality");
        var easyRuns = template.Count(d => d.Kind == "Easy");

        var qualityPerRun = qualityRuns == 0 ? 0 : RoundToTenth(qualityTotal / qualityRuns);
        var easyPerRun = easyRuns == 0 ? 0 : RoundToTenth(easyTotal / easyRuns);

        var weekDays = new List<TrainingDayPlan>();
        var remainingMiles = totalMileage;

        foreach (var item in template)
        {
            if (item.Kind == "Off")
            {
                weekDays.Add(new TrainingDayPlan
                {
                    Day = item.Day,
                    SessionType = "Off Day",
                    DistanceMiles = null,
                    PaceTarget = "Off"
                });
                continue;
            }

            double plannedDistance;
            string sessionType;
            string paceTarget;

            if (item.Kind == "Long")
            {
                plannedDistance = longRunMileage;
                sessionType = "Long Run";
                paceTarget = FormatPace(OffsetPaceSeconds(racePace, 45));
            }
            else if (item.Kind == "Quality")
            {
                plannedDistance = qualityPerRun;
                if (item.QualityType == "Tempo")
                {
                    sessionType = "Tempo Run";
                    paceTarget = FormatPace(OffsetPaceSeconds(racePace, 20));
                }
                else
                {
                    sessionType = "Interval Session";
                    paceTarget = FormatPace(OffsetPaceSeconds(racePace, -20));
                }
            }
            else
            {
                plannedDistance = easyPerRun;
                sessionType = "Easy Run";
                paceTarget = FormatPace(OffsetPaceSeconds(racePace, 75));
            }

            plannedDistance = RoundToTenth(Math.Max(2.0, plannedDistance));

            weekDays.Add(new TrainingDayPlan
            {
                Day = item.Day,
                SessionType = sessionType,
                DistanceMiles = plannedDistance,
                PaceTarget = paceTarget
            });

            remainingMiles = RoundToTenth(remainingMiles - plannedDistance);
        }

        var adjustTarget = weekDays.LastOrDefault(d => d.DistanceMiles.HasValue && d.SessionType == "Easy Run")
                           ?? weekDays.LastOrDefault(d => d.DistanceMiles.HasValue);

        if (adjustTarget != null && Math.Abs(remainingMiles) >= 0.1)
        {
            adjustTarget.DistanceMiles = RoundToTenth(Math.Max(2.0, adjustTarget.DistanceMiles!.Value + remainingMiles));
        }

        if (isBeginner && weekNumber % 2 == 0)
        {
            var beginnerQuality = weekDays.FirstOrDefault(d => d.SessionType == "Interval Session");
            if (beginnerQuality != null)
            {
                beginnerQuality.SessionType = "Tempo Run";
                beginnerQuality.PaceTarget = FormatPace(OffsetPaceSeconds(racePace, 20));
            }
        }

        return weekDays;
    }

    private static List<(string Day, string Kind, string QualityType)> GetTemplateForExperience(string experienceLevel)
    {
        return experienceLevel switch
        {
            "Advanced" => new List<(string, string, string)>
            {
                ("Mon", "Easy", ""),
                ("Tue", "Quality", "Intervals"),
                ("Wed", "Easy", ""),
                ("Thu", "Quality", "Tempo"),
                ("Fri", "Off", ""),
                ("Sat", "Easy", ""),
                ("Sun", "Long", "")
            },
            "Intermediate" => new List<(string, string, string)>
            {
                ("Mon", "Off", ""),
                ("Tue", "Quality", "Intervals"),
                ("Wed", "Easy", ""),
                ("Thu", "Quality", "Tempo"),
                ("Fri", "Off", ""),
                ("Sat", "Easy", ""),
                ("Sun", "Long", "")
            },
            _ => new List<(string, string, string)>
            {
                ("Mon", "Off", ""),
                ("Tue", "Easy", ""),
                ("Wed", "Off", ""),
                ("Thu", "Quality", "Intervals"),
                ("Fri", "Off", ""),
                ("Sat", "Easy", ""),
                ("Sun", "Long", "")
            }
        };
    }

    private static double CalculateWeeklyMileage(int week, int totalWeeks, double startMileage, double peakMileage)
    {
        if (totalWeeks <= 2)
        {
            return RoundToTenth(Math.Max(startMileage, peakMileage * (week == totalWeeks ? 0.75 : 0.9)));
        }

        if (week == totalWeeks)
        {
            return RoundToTenth(peakMileage * 0.6);
        }

        if (week == totalWeeks - 1)
        {
            return RoundToTenth(peakMileage * 0.8);
        }

        var buildWeeks = Math.Max(1, totalWeeks - 2);
        var progress = buildWeeks == 1 ? 1 : (double)(week - 1) / (buildWeeks - 1);
        var mileage = startMileage + ((peakMileage - startMileage) * progress);

        if (week % 4 == 0)
        {
            mileage *= 0.9;
        }

        return RoundToTenth(mileage);
    }

    private static double CalculateLongRun(double weekMileage, double peakMileage, double peakLongRun)
    {
        var ratio = peakMileage == 0 ? 0 : weekMileage / peakMileage;
        var longRun = peakLongRun * ratio;
        longRun = Math.Min(longRun, weekMileage * 0.4);
        longRun = Math.Max(3.0, longRun);
        return RoundToTenth(longRun);
    }

    private static string GetWeekFocus(int week, int totalWeeks)
    {
        if (week == totalWeeks)
        {
            return "Race week taper and sharpness";
        }

        if (week == totalWeeks - 1)
        {
            return "Taper and maintain rhythm";
        }

        if (week % 4 == 0)
        {
            return "Cutback and recovery";
        }

        return "Build endurance and consistency";
    }

    private static bool TryParseGoalTime(string goalTimeInput, out TimeSpan goalTime)
    {
        goalTime = TimeSpan.Zero;
        if (string.IsNullOrWhiteSpace(goalTimeInput))
        {
            return false;
        }

        return TimeSpan.TryParse(goalTimeInput, out goalTime) && goalTime > TimeSpan.Zero;
    }

    private static double GetRaceMiles(string raceDistance)
    {
        return raceDistance switch
        {
            "5K" => 3.1,
            "10K" => 6.2,
            "Half Marathon" => 13.1,
            "Marathon" => 26.2,
            _ => 6.2
        };
    }

    private static double GetStartingMileage(string raceDistance, string experienceLevel)
    {
        return (raceDistance, experienceLevel) switch
        {
            ("5K", "Beginner") => 10,
            ("5K", "Intermediate") => 14,
            ("5K", "Advanced") => 18,
            ("10K", "Beginner") => 14,
            ("10K", "Intermediate") => 20,
            ("10K", "Advanced") => 26,
            ("Half Marathon", "Beginner") => 18,
            ("Half Marathon", "Intermediate") => 24,
            ("Half Marathon", "Advanced") => 32,
            ("Marathon", "Beginner") => 22,
            ("Marathon", "Intermediate") => 30,
            ("Marathon", "Advanced") => 40,
            _ => 16
        };
    }

    private static double GetPeakMileage(string raceDistance, string experienceLevel)
    {
        return (raceDistance, experienceLevel) switch
        {
            ("5K", "Beginner") => 18,
            ("5K", "Intermediate") => 25,
            ("5K", "Advanced") => 32,
            ("10K", "Beginner") => 24,
            ("10K", "Intermediate") => 32,
            ("10K", "Advanced") => 42,
            ("Half Marathon", "Beginner") => 30,
            ("Half Marathon", "Intermediate") => 40,
            ("Half Marathon", "Advanced") => 55,
            ("Marathon", "Beginner") => 35,
            ("Marathon", "Intermediate") => 50,
            ("Marathon", "Advanced") => 65,
            _ => 30
        };
    }

    private static double GetPeakLongRun(string raceDistance, string experienceLevel)
    {
        return (raceDistance, experienceLevel) switch
        {
            ("5K", "Beginner") => 6,
            ("5K", "Intermediate") => 8,
            ("5K", "Advanced") => 10,
            ("10K", "Beginner") => 9,
            ("10K", "Intermediate") => 11,
            ("10K", "Advanced") => 13,
            ("Half Marathon", "Beginner") => 11,
            ("Half Marathon", "Intermediate") => 13,
            ("Half Marathon", "Advanced") => 15,
            ("Marathon", "Beginner") => 16,
            ("Marathon", "Intermediate") => 18,
            ("Marathon", "Advanced") => 20,
            _ => 10
        };
    }

    private static string FormatPace(double paceMinutesPerMile)
    {
        var totalSeconds = (int)Math.Round(paceMinutesPerMile * 60);
        var minutes = totalSeconds / 60;
        var seconds = totalSeconds % 60;
        return $"{minutes}:{seconds:00}";
    }

    private static double OffsetPaceSeconds(double basePaceMinutesPerMile, int offsetSeconds)
    {
        var totalSeconds = Math.Max(180, (int)Math.Round(basePaceMinutesPerMile * 60) + offsetSeconds);
        return totalSeconds / 60.0;
    }

    private static double RoundToTenth(double value)
    {
        return Math.Round(value, 1, MidpointRounding.AwayFromZero);
    }
}
