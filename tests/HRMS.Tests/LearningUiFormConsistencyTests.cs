using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using HrmsLogin.Pages.Learning;
using Xunit;

namespace HRMS.Tests;

public class LearningUiFormConsistencyTests
{
    private static string FindRepoRoot()
    {
        var current = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(current))
        {
            if (File.Exists(Path.Combine(current, "HRMS.Login.csproj")))
            {
                return current;
            }
            var parent = Directory.GetParent(current);
            if (parent == null) break;
            current = parent.FullName;
        }
        throw new InvalidOperationException("Could not locate repository root containing HRMS.Login.csproj.");
    }

    [Theory]
    [InlineData("Pages/Learning/MyTraining.cshtml", typeof(MyTrainingModel))]
    [InlineData("Pages/Learning/Catalog.cshtml", typeof(CatalogModel))]
    [InlineData("Pages/Learning/Player.cshtml", typeof(PlayerModel))]
    [InlineData("Pages/Learning/Quiz.cshtml", typeof(QuizModel))]
    [InlineData("Pages/Learning/Certificate.cshtml", typeof(CertificateModel))]
    [InlineData("Pages/Learning/TeamTraining.cshtml", typeof(TeamTrainingModel))]
    [InlineData("Pages/Learning/Records.cshtml", typeof(RecordsModel))]
    [InlineData("Pages/Learning/Audit.cshtml", typeof(AuditModel))]
    [InlineData("Pages/Learning/Manage.cshtml", typeof(ManageModel))]
    [InlineData("Pages/Learning/AssignUsers.cshtml", typeof(AssignUsersModel))]
    [InlineData("Pages/Learning/SharedLibrary.cshtml", typeof(SharedLibraryModel))]
    [InlineData("Pages/Learning/SharedAudience.cshtml", typeof(SharedAudienceModel))]
    [InlineData("Pages/Learning/CourseEdit.cshtml", typeof(CourseEditModel))]
    [InlineData("Pages/Learning/SharedCourseEdit.cshtml", typeof(SharedCourseEditModel))]
    public void AllPages_Forms_MatchPageModelHandlersAndProperties(string relativePath, Type pageModelType)
    {
        var repoRoot = FindRepoRoot();
        var fullPath = Path.Combine(repoRoot, relativePath);
        Assert.True(File.Exists(fullPath), $"File {fullPath} should exist.");

        var content = File.ReadAllText(fullPath);

        // Find all forms
        var formRegex = new Regex(@"<form\b([^>]*?)>", RegexOptions.IgnoreCase | RegexOptions.Singleline);
        var handlerRegex = new Regex(@"asp-page-handler=[""']([^""']+)[""']", RegexOptions.IgnoreCase);
        var routeParamRegex = new Regex(@"asp-route-([a-zA-Z0-9]+)=[""']([^""']+)[""']", RegexOptions.IgnoreCase);

        var formMatches = formRegex.Matches(content);
        var methods = pageModelType.GetMethods(BindingFlags.Public | BindingFlags.Instance);

        foreach (Match formMatch in formMatches)
        {
            var formAttributes = formMatch.Groups[1].Value;
            var handlerMatch = handlerRegex.Match(formAttributes);
            if (handlerMatch.Success)
            {
                var handlerName = handlerMatch.Groups[1].Value;

                // Match against OnPost{handlerName}Async or OnPost{handlerName}
                var matchingMethod = methods.FirstOrDefault(m =>
                    string.Equals(m.Name, $"OnPost{handlerName}Async", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(m.Name, $"OnPost{handlerName}", StringComparison.OrdinalIgnoreCase));

                Assert.True(
                    matchingMethod != null,
                    $"Form in '{relativePath}' specifies asp-page-handler='{handlerName}', but '{pageModelType.Name}' does not declare 'OnPost{handlerName}' or 'OnPost{handlerName}Async'.");

                // Check asp-route-* parameters
                var routeMatches = routeParamRegex.Matches(formAttributes);
                var methodParams = matchingMethod.GetParameters();

                foreach (Match routeMatch in routeMatches)
                {
                    var paramName = routeMatch.Groups[1].Value;
                    var paramMatches = methodParams.Any(p =>
                        string.Equals(p.Name, paramName, StringComparison.OrdinalIgnoreCase));

                    Assert.True(
                        paramMatches,
                        $"Form in '{relativePath}' has asp-route-{paramName}, but handler '{matchingMethod.Name}' has no parameter named '{paramName}'.");
                }
            }
            else
            {
                // Check if it is a GET form
                var methodMatch = Regex.Match(formAttributes, @"\bmethod=[""']([^""']+)[""']", RegexOptions.IgnoreCase);
                var isGet = methodMatch.Success && string.Equals(methodMatch.Groups[1].Value, "get", StringComparison.OrdinalIgnoreCase);

                if (isGet)
                {
                    var defaultGet = methods.FirstOrDefault(m =>
                        string.Equals(m.Name, "OnGetAsync", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(m.Name, "OnGet", StringComparison.OrdinalIgnoreCase));

                    Assert.True(
                        defaultGet != null,
                        $"GET form in '{relativePath}' has no matching OnGet or OnGetAsync handler on '{pageModelType.Name}'.");
                }
                else
                {
                    // Form with no explicit asp-page-handler posts to default OnPost / OnPostAsync
                    var defaultPost = methods.FirstOrDefault(m =>
                        string.Equals(m.Name, "OnPostAsync", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(m.Name, "OnPost", StringComparison.OrdinalIgnoreCase));

                    Assert.True(
                        defaultPost != null,
                        $"Form in '{relativePath}' has no asp-page-handler, but '{pageModelType.Name}' does not declare 'OnPost' or 'OnPostAsync'.");
                }
            }
        }
    }

    [Theory]
    [InlineData("Pages/Learning/Quiz.cshtml", typeof(QuizModel))]
    public void QuizPage_InputNames_MatchPageModelProperties(string relativePath, Type pageModelType)
    {
        var repoRoot = FindRepoRoot();
        var fullPath = Path.Combine(repoRoot, relativePath);
        var content = File.ReadAllText(fullPath);

        var inputNameRegex = new Regex(@"<input\b[^>]*?\bname=[""']([^""'\[\]]+)(?:\[[^""']*\])?[""']", RegexOptions.IgnoreCase);
        var matches = inputNameRegex.Matches(content);

        var properties = pageModelType.GetProperties(BindingFlags.Public | BindingFlags.Instance);

        foreach (Match match in matches)
        {
            var boundName = match.Groups[1].Value;
            var propExists = properties.Any(p => string.Equals(p.Name, boundName, StringComparison.OrdinalIgnoreCase));

            Assert.True(
                propExists,
                $"Input with name '{boundName}' in '{relativePath}' does not match any property on '{pageModelType.Name}'.");
        }
    }

    [Fact]
    public void CourseEdit_InputNames_MatchModelStructure()
    {
        var repoRoot = FindRepoRoot();
        var fullPath = Path.Combine(repoRoot, "Pages/Learning/CourseEdit.cshtml");
        var content = File.ReadAllText(fullPath);

        // Check for asp-for and name attributes
        var aspForRegex = new Regex(@"asp-for=[""']([^""']+)[""']", RegexOptions.IgnoreCase);
        var inputProps = typeof(CourseEditModel.CourseInputForm).GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (Match match in aspForRegex.Matches(content))
        {
            var fieldPath = match.Groups[1].Value;
            if (fieldPath.Equals("CourseId", StringComparison.OrdinalIgnoreCase)) continue;

            if (fieldPath.StartsWith("Input.", StringComparison.OrdinalIgnoreCase))
            {
                var subProp = fieldPath.Substring(6);
                Assert.True(inputProps.Contains(subProp), $"CourseEdit asp-for='{fieldPath}' does not exist on CourseInputForm.");
            }
        }
    }

    [Fact]
    public void SharedCourseEdit_InputNames_MatchModelStructure()
    {
        var repoRoot = FindRepoRoot();
        var fullPath = Path.Combine(repoRoot, "Pages/Learning/SharedCourseEdit.cshtml");
        var content = File.ReadAllText(fullPath);

        var aspForRegex = new Regex(@"asp-for=[""']([^""']+)[""']", RegexOptions.IgnoreCase);
        var inputProps = typeof(SharedCourseEditModel.SharedCourseFormInput).GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (Match match in aspForRegex.Matches(content))
        {
            var fieldPath = match.Groups[1].Value;
            if (fieldPath.StartsWith("Input.", StringComparison.OrdinalIgnoreCase))
            {
                var subProp = fieldPath.Substring(6);
                Assert.True(inputProps.Contains(subProp), $"SharedCourseEdit asp-for='{fieldPath}' does not exist on SharedCourseFormInput.");
            }
        }
    }

    [Theory]
    [InlineData("Pages/Learning/MyTraining.cshtml")]
    [InlineData("Pages/Learning/Catalog.cshtml")]
    [InlineData("Pages/Learning/Player.cshtml")]
    [InlineData("Pages/Learning/Quiz.cshtml")]
    [InlineData("Pages/Learning/Certificate.cshtml")]
    [InlineData("Pages/Learning/TeamTraining.cshtml")]
    [InlineData("Pages/Learning/Records.cshtml")]
    [InlineData("Pages/Learning/Audit.cshtml")]
    [InlineData("Pages/Learning/Manage.cshtml")]
    [InlineData("Pages/Learning/AssignUsers.cshtml")]
    [InlineData("Pages/Learning/SharedLibrary.cshtml")]
    [InlineData("Pages/Learning/SharedAudience.cshtml")]
    [InlineData("Pages/Learning/CourseEdit.cshtml")]
    [InlineData("Pages/Learning/SharedCourseEdit.cshtml")]
    public void AllPages_ContainNoInlineStyleAttributes(string relativePath)
    {
        var repoRoot = FindRepoRoot();
        var fullPath = Path.Combine(repoRoot, relativePath);
        var content = File.ReadAllText(fullPath);

        // Find all style attributes
        var styleAttrRegex = new Regex(@"\bstyle\s*=\s*[""']([^""']*)[""']", RegexOptions.IgnoreCase);
        var matches = styleAttrRegex.Matches(content);

        foreach (Match match in matches)
        {
            var styleVal = match.Groups[1].Value.Trim();
            // Only dynamic CSS variable for progress bar percentage is allowed
            var isDynamicProgressVar = Regex.IsMatch(styleVal, @"^--lms-progress:\s*@\([^)]+\)%;?$");

            Assert.True(
                isDynamicProgressVar,
                $"Found presentational inline style attribute in '{relativePath}': '{match.Value}'. All visual styling must use classes from learning.css.");
        }
    }

    [Theory]
    [InlineData("Pages/Learning/MyTraining.cshtml")]
    [InlineData("Pages/Learning/Catalog.cshtml")]
    [InlineData("Pages/Learning/Player.cshtml")]
    [InlineData("Pages/Learning/Quiz.cshtml")]
    [InlineData("Pages/Learning/Certificate.cshtml")]
    [InlineData("Pages/Learning/TeamTraining.cshtml")]
    [InlineData("Pages/Learning/Records.cshtml")]
    [InlineData("Pages/Learning/Audit.cshtml")]
    [InlineData("Pages/Learning/Manage.cshtml")]
    [InlineData("Pages/Learning/AssignUsers.cshtml")]
    [InlineData("Pages/Learning/SharedLibrary.cshtml")]
    [InlineData("Pages/Learning/SharedAudience.cshtml")]
    [InlineData("Pages/Learning/CourseEdit.cshtml")]
    [InlineData("Pages/Learning/SharedCourseEdit.cshtml")]
    public void AllPages_UseSvgIconsInsteadOfEmojis(string relativePath)
    {
        var repoRoot = FindRepoRoot();
        var fullPath = Path.Combine(repoRoot, relativePath);
        var content = File.ReadAllText(fullPath);

        // Disallow common emoji icons in markup
        var forbiddenEmojis = new[] { "📚", "🎯", "👥", "⚙️", "📊", "📜", "⏳", "⚠️", "🏆", "⚡", "🔄", "📖", "🎓", "📄", "🔍", "⏱️", "📝", "🔒", "🖨️", "🌐", "🏢", "👤", "➕", "💾", "ℹ️" };

        foreach (var emoji in forbiddenEmojis)
        {
            Assert.False(
                content.Contains(emoji),
                $"File '{relativePath}' still contains emoji icon '{emoji}'. Replace with inline SVG or _DashboardIcon.");
        }
    }

    [Theory]
    [InlineData("Pages/Learning/MyTraining.cshtml", new[] { "lms-hero", "Recertify", "Required", "In Progress" })]
    [InlineData("Pages/Learning/Catalog.cshtml", new[] { "lms-detail-dialog", "Enroll", "lms-search-box" })]
    [InlineData("Pages/Learning/Player.cshtml", new[] { "player-wrap", "player-sidebar", "Complete", "Start" })]
    [InlineData("Pages/Learning/Quiz.cshtml", new[] { "lms-quiz-container", "Submit", "lms-radio-card", "quizTimer" })]
    [InlineData("Pages/Learning/Certificate.cshtml", new[] { "lms-certificate-frame", "lms-cert-code", "window.print()" })]
    [InlineData("Pages/Learning/TeamTraining.cshtml", new[] { "lms-team-card", "SendReminder", "lms-subrow" })]
    [InlineData("Pages/Learning/Records.cshtml", new[] { "lms-table", "ExportCsv", "data-label" })]
    [InlineData("Pages/Learning/Audit.cshtml", new[] { "audit-trail-page", "ExportCsv", "_LearningAuditTrailBody" })]
    [InlineData("Pages/Learning/Manage.cshtml", new[] { "AssignUsers", "TogglePublish", "Archive" })]
    [InlineData("Pages/Learning/AssignUsers.cshtml", new[] { "lms-assign-grid", "Assign", "Unassign", "UpdateAudienceRules", "CopyFromPreviousVersion" })]
    [InlineData("Pages/Learning/SharedLibrary.cshtml", new[] { "SubmitVersion", "PublishVersion", "ArchiveCourse", "RestoreCourse", "CreateDraft" })]
    [InlineData("Pages/Learning/SharedAudience.cshtml", new[] { "SaveAudience", "ResetDraftAudience", "lms-scope-card", "audiencePickerPanel" })]
    [InlineData("Pages/Learning/CourseEdit.cshtml", new[] { "lms-stepper", "modulesContainer", "questionsContainer", "lms-sticky-footer", "CourseId" })]
    [InlineData("Pages/Learning/SharedCourseEdit.cshtml", new[] { "lms-stepper", "modulesContainer", "questionsContainer", "lms-sticky-footer", "CreateDraft" })]
    public void EveryLmsPage_ContainsRequiredKeyElementsAndStructure(string relativePath, string[] keyElements)
    {
        var repoRoot = FindRepoRoot();
        var fullPath = Path.Combine(repoRoot, relativePath);
        Assert.True(File.Exists(fullPath), $"File {fullPath} should exist.");

        var content = File.ReadAllText(fullPath);

        foreach (var element in keyElements)
        {
            Assert.True(
                content.Contains(element),
                $"Page '{relativePath}' is missing expected key element or handler: '{element}'.");
        }
    }

    [Fact]
    public void LearningCss_DefinesGeneralLmsHiddenClass()
    {
        var repoRoot = FindRepoRoot();
        var cssPath = Path.Combine(repoRoot, "wwwroot", "css", "learning.css");
        Assert.True(File.Exists(cssPath), $"File {cssPath} should exist.");

        var content = File.ReadAllText(cssPath);

        // Assert .lms-hidden is defined generally with display: none !important;
        var hiddenRegex = new Regex(@"\.lms-hidden\s*\{[^}]*display\s*:\s*none\s*!important\s*;?[^}]*\}", RegexOptions.IgnoreCase);
        Assert.True(hiddenRegex.IsMatch(content), "learning.css must contain a general '.lms-hidden { display: none !important; }' rule.");
    }

    [Theory]
    [InlineData("Pages/Learning/CourseEdit.cshtml")]
    [InlineData("Pages/Learning/SharedCourseEdit.cshtml")]
    public void CourseEditors_ContainPartAAndPartDElements(string relativePath)
    {
        var repoRoot = FindRepoRoot();
        var fullPath = Path.Combine(repoRoot, relativePath);
        Assert.True(File.Exists(fullPath), $"File {fullPath} should exist.");

        var content = File.ReadAllText(fullPath);

        // Part A: Alert banner, empty state, full-width add buttons
        Assert.Contains("id=\"editorNotice\"", content);
        Assert.Contains("role=\"alert\"", content);
        Assert.Contains("id=\"questionsEmpty\"", content);
        Assert.Contains("class=\"lms-empty-state", content);
        Assert.Contains("lms-add-row", content);
        Assert.Contains("lms-add-btn", content);

        // Part D1: Collapsible module cards
        Assert.Contains("module-collapse-btn", content);
        Assert.Contains("toggleModuleCollapse", content);
        Assert.Contains("toggleAllModules", content);

        // Part D2: Drag handles and native drag-and-drop
        Assert.Contains("lms-drag-handle", content);
        Assert.Contains("setupDragAndDrop", content);

        // Part D3: Unsaved changes warning
        Assert.Contains("id=\"unsavedIndicator\"", content);
        Assert.Contains("lms-warn-unsaved", content);
        Assert.Contains("beforeunload", content);

        // Part D4: Duplicate question and module
        Assert.Contains("duplicateModule", content);
        Assert.Contains("duplicateQuestion", content);

        // Part D5: Client-side import questions
        Assert.Contains("id=\"importQuestionsPanel\"", content);
        Assert.Contains("parseImportQuestions", content);
        Assert.Contains("confirmImportQuestions", content);

        // Part D6: Duration summary & mismatch warning, URL hash step persistence
        Assert.Contains("id=\"modulesTotalDuration\"", content);
        Assert.Contains("id=\"modulesDurationWarning\"", content);
        Assert.Contains("replaceState", content);
    }

    [Fact]
    public void CoursePlayer_UsesContentFirstWideLayoutWithCollapsibleRightModulesAndI18n()
    {
        var repoRoot = FindRepoRoot();
        var playerHtml = File.ReadAllText(Path.Combine(repoRoot, "Pages", "Learning", "Player.cshtml"));
        var css = File.ReadAllText(Path.Combine(repoRoot, "wwwroot", "css", "learning.css"));
        var jsPath = Path.Combine(repoRoot, "wwwroot", "js", "learning-player.js");

        Assert.True(File.Exists(jsPath), "wwwroot/js/learning-player.js must exist.");
        var js = File.ReadAllText(jsPath);

        Assert.Contains("lms-player-container", playerHtml);
        Assert.Contains("player-outline-toggle", playerHtml);
        Assert.Contains("learning-player.js", playerHtml);

        var mainIdx = playerHtml.IndexOf("<main class=\"player-card\">", StringComparison.Ordinal);
        var asideIdx = playerHtml.IndexOf("<aside id=\"playerOutlineSidebar\" class=\"player-sidebar\"", StringComparison.Ordinal);
        Assert.True(mainIdx >= 0 && asideIdx > mainIdx, "Main lesson card must precede right-hand Course Modules panel in markup.");

        Assert.Contains(".lms-player-container", css);
        Assert.Contains(".player-wrap.is-outline-collapsed", css);
        Assert.Contains("minmax(0, 1fr) 260px", css);

        Assert.Contains("is-outline-collapsed", js);
        Assert.Contains("hrms.lms.player.outlineCollapsed", js);

        foreach (var culture in new[] { "ms", "zh-CN" })
        {
            var json = File.ReadAllText(Path.Combine(repoRoot, "Resources", "i18n", culture, "learning.json"));
            var map = JsonSerializer.Deserialize<Dictionary<string, string>>(json);
            Assert.NotNull(map);
            Assert.True(map.ContainsKey("Hide Modules"));
            Assert.True(map.ContainsKey("Show Modules"));
            Assert.True(map.ContainsKey("Modules ({0}/{1})"));
            Assert.True(map.ContainsKey("Collapse course modules"));
            Assert.True(map.ContainsKey("Toggle course modules panel"));
        }
    }
}
