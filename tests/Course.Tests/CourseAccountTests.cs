using System.Text.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using UniversityLoanFund.Application.Accounts;
using UniversityLoanFund.Domain.Accounts;
using UniversityLoanFund.Infrastructure.Accounts;
using UniversityLoanFund.Web.Components.Shared;

namespace Course.Tests;

public sealed class CourseAccountTests
{
    private static CourseAccountData Template() => JsonCourseAccountStore.LoadSeed(Path.Combine(AppContext.BaseDirectory, "Data", "accounts.json"));
    private static (CourseAccountService Service, JsonCourseAccountStore Store, Clock Time) World()
    {
        var clock = new Clock();
        var store = new JsonCourseAccountStore(Template());
        return (new(store, clock), store, clock);
    }
    private static AccountView Ready(CourseAccountService service, string role)
    {
        var sample = service.Samples.First(x => x.Role == role && x.IsActive);
        Assert.Equal(AccountResult.Saved, service.Login(sample.UserName, sample.UserName));
        Assert.Equal(AccountResult.Saved, service.AcceptDocuments(true));
        Assert.Equal(AccountResult.Saved, service.ChangePassword(sample.UserName, "course-test-only", "course-test-only"));
        return service.Current!;
    }

    [Fact]
    public void InitialPasswordCannotOpenRolePagesOrSkipAcceptance()
    {
        var (service, store, _) = World();
        var sample = service.Samples.First(x => x.Role == CourseRoles.SuperAdmin);
        Assert.Equal(AccountResult.Saved, service.Login(sample.UserName, sample.UserName));
        Assert.False(service.CanManageAccounts);
        Assert.Equal("/Account/Manage/AcceptFundDocuments", service.Access("super-admin/users").Destination);
        Assert.Equal(AccountResult.AcceptanceRequired, service.ChangePassword(sample.UserName, "new-demo-only", "new-demo-only"));
        Assert.Equal(AccountResult.AcceptanceRequired, service.AcceptDocuments(false));
        Assert.Null(service.Current!.DocumentsAcceptedAtUtc);
        Assert.Equal(AccountResult.Saved, service.AcceptDocuments(true));
        Assert.Equal(AccountResult.Saved, service.AcceptDocuments(true));
        Assert.Single(store.Data.Events, x => x.Kind == "DocumentsAccepted");
        Assert.Equal("/Account/Manage/ChangePassword", service.Access("super-admin/users").Destination);
        Assert.False(service.Access("/super-admin").Allowed);
        Assert.Equal(AccountResult.Saved, service.ChangePassword(sample.UserName, "new-demo-only", "new-demo-only"));
        Assert.True(service.CanManageAccounts);
    }

    [Theory]
    [InlineData("Member", "/employee", true)]
    [InlineData("Member", "/super-admin/users", false)]
    [InlineData("FundAdmin", "/admin", true)]
    [InlineData("FundAdmin", "/financial-admin", false)]
    [InlineData("FundAdmin", "/super-admin/users", true)]
    [InlineData("FinancialAdmin", "/financial-admin", true)]
    [InlineData("FinancialAdmin", "/super-admin/users", false)]
    [InlineData("SuperAdmin", "/super-admin", true)]
    [InlineData("SuperAdmin", "/admin", false)]
    [InlineData("SuperAdmin", "/financial-admin", false)]
    public void RoleDestinationsDoNotGrantEachOthersOperations(string role, string path, bool expected)
    {
        var (service, _, _) = World();
        Ready(service, role);
        Assert.Equal(expected, service.Access(path).Allowed);
        Assert.True(service.Access("/Account/Manage/ChangePassword").Allowed);
    }

    [Fact]
    public void LoginUsesNormalizedUserNameAndNeutralFailures()
    {
        var (service, _, _) = World();
        var member = service.Samples.First(x => x.Role == CourseRoles.Member);
        Assert.Equal(AccountResult.Saved, service.Login("  MEMBER.ONE  ", member.UserName));
        service.Logout();
        Assert.Equal(AccountResult.Saved, service.Login("member.one", member.UserName));
        Assert.Equal(AccountResult.InvalidLogin, service.Login("0004", member.UserName));
        Assert.Equal(AccountResult.InvalidLogin, service.Login("unknown", "wrong"));
        var inactive = service.Samples.Single(x => !x.IsActive);
        Assert.Equal(AccountResult.InvalidLogin, service.Login(inactive.UserName, inactive.UserName));
        Assert.Null(service.Current);
    }

    [Theory]
    [InlineData("  Member.One  ", "member.one")]
    [InlineData("Demo_2-test", "demo_2-test")]
    [InlineData("ab", null)]
    [InlineData("12345", null)]
    [InlineData("member one", null)]
    [InlineData("member@example", null)]
    [InlineData("عضو", null)]
    [InlineData("abcdefghijklmnopqrstuvwxyz1234567", null)]
    [InlineData(null, null)]
    public void UserNamesHaveOneBoundedCanonicalForm(string? input, string? expected)
    {
        Assert.Equal(expected, CourseAccountRules.NormalizeUserName(input));
    }

    [Fact]
    public void SeedRejectsInvalidOrNoncanonicalUserNames()
    {
        foreach (var value in new[] { "Member.One", " member.one", "12345", "member one" })
        {
            var json = JsonSerializer.Serialize(Template(), JsonSerializerOptions.Web)
                .Replace("member.one", value, StringComparison.Ordinal);
            var data = JsonSerializer.Deserialize<CourseAccountData>(json, JsonSerializerOptions.Web)!;
            Assert.Throws<InvalidDataException>(() => new JsonCourseAccountStore(data));
        }
    }

    [Fact]
    public void AdministratorCreationUsesCanonicalUniquenessAndUserNameSearch()
    {
        var (service, _, _) = World();
        Ready(service, CourseRoles.SuperAdmin);
        Assert.Equal(AccountResult.DuplicateUserName, service.CreateAdministrator("نمونه", " MEMBER.ONE ", CourseRoles.FundAdmin));
        Assert.Equal(AccountResult.Invalid, service.CreateAdministrator("نمونه", "12345", CourseRoles.FundAdmin));
        var matches = service.List("MEMBER.", 1);
        Assert.Equal(3, matches.TotalCount);
        Assert.All(matches.Items, item => Assert.StartsWith("member.", item.UserName, StringComparison.Ordinal));
    }

    [Fact]
    public void FailureLockoutUsesRealSecurityTimeAndCanExpire()
    {
        var (service, _, clock) = World();
        var sample = service.Samples[0];
        for (var i = 0; i < 5; i++) Assert.Equal(AccountResult.InvalidLogin, service.Login(sample.UserName, "wrong"));
        Assert.Equal(AccountResult.InvalidLogin, service.Login(sample.UserName, sample.UserName));
        clock.Now = clock.Now.AddMinutes(16);
        Assert.Equal(AccountResult.Saved, service.Login(sample.UserName, sample.UserName));
    }

    [Fact]
    public void PasswordChangeValidatesCurrentConfirmationLengthAndUserName()
    {
        var (service, store, _) = World();
        var member = Ready(service, CourseRoles.Member);
        var before = store.Data.Events.Count;
        Assert.Equal(AccountResult.InvalidPassword, service.ChangePassword("wrong", "valid-demo", "valid-demo"));
        Assert.Equal(AccountResult.InvalidPassword, service.ChangePassword("course-test-only", "short", "short"));
        Assert.Equal(AccountResult.InvalidPassword, service.ChangePassword("course-test-only", "valid-demo", "different"));
        Assert.Equal(AccountResult.InvalidPassword, service.ChangePassword("course-test-only", member.UserName, member.UserName));
        Assert.Equal(before, store.Data.Events.Count);
        Assert.Equal(AccountResult.Saved, service.ChangePassword("course-test-only", "changed-demo", "changed-demo"));
        Assert.DoesNotContain("changed-demo", JsonSerializer.Serialize(store.Data), StringComparison.Ordinal);
        Assert.DoesNotContain("course-test-only", JsonSerializer.Serialize(store.Data), StringComparison.Ordinal);
        service.Logout();
        Assert.Equal(AccountResult.InvalidLogin, service.Login(member.UserName, "course-test-only"));
        Assert.Equal(AccountResult.Saved, service.Login(member.UserName, "changed-demo"));
        Assert.True(service.IsReady);
    }

    [Fact]
    public void FundAdminSeesAndManagesOnlyLinkedOrdinaryAccounts()
    {
        var (service, _, _) = World();
        Ready(service, CourseRoles.FundAdmin);
        var list = service.List(null, 1);
        Assert.Equal(3, list.TotalCount);
        Assert.All(list.Items, x => { Assert.Equal(CourseRoles.Member, x.Role); Assert.NotNull(x.EmployeeId); });
        var administrator = service.Samples.Single(x => x.Role == CourseRoles.FinancialAdmin);
        Assert.Equal(AccountResult.Forbidden, service.UpdateAccount(administrator.Id, administrator.Version, CourseRoles.Member, false));
        Assert.Equal(AccountResult.Forbidden, service.ResetPassword(administrator.Id, administrator.Version, "new-test-password", "new-test-password"));
        var member = list.Items[0];
        Assert.Equal(AccountResult.Forbidden, service.UpdateAccount(member.Id, member.Version, CourseRoles.FinancialAdmin, true));
        Assert.Equal(AccountResult.Forbidden, service.CreateAdministrator("نمونه", "replacement.demo", CourseRoles.FinancialAdmin));
        Assert.Equal(AccountResult.Forbidden, service.SetPersonnelCodeRequired(false));
    }

    [Fact]
    public void ProtectedAccountAndInactiveRoleHolderCannotBeBypassed()
    {
        var (service, store, _) = World();
        var self = Ready(service, CourseRoles.SuperAdmin);
        Assert.Equal(AccountResult.Forbidden, service.UpdateAccount(self.Id, self.Version, CourseRoles.Member, false));
        Assert.Equal(AccountResult.Forbidden, service.ResetPassword(self.Id, self.Version, "new-test-password", "new-test-password"));
        Assert.Equal(AccountResult.Forbidden, service.CreateAdministrator("نمونه", "replacement.demo", CourseRoles.SuperAdmin));
        var admin = service.Samples.Single(x => x.Role == CourseRoles.FundAdmin);
        Assert.Equal(AccountResult.Saved, service.UpdateAccount(admin.Id, admin.Version, admin.Role, false));
        Assert.Equal(AccountResult.RoleOccupied, service.CreateAdministrator("نمونه", "replacement.demo", CourseRoles.FundAdmin));
        Assert.Equal(CourseRoles.FundAdmin, store.Data.Accounts.Single(x => x.Id == admin.Id).Role);
        var member = service.Samples.First(x => x.Role == CourseRoles.Member);
        Assert.Equal(AccountResult.RoleOccupied, service.UpdateAccount(member.Id, member.Version, CourseRoles.FundAdmin, true));
    }

    [Fact]
    public void ReassignmentAndAdministratorCreationRetainHistoryAndRequireOnboarding()
    {
        var (service, store, _) = World();
        Ready(service, CourseRoles.SuperAdmin);
        var admin = service.Samples.Single(x => x.Role == CourseRoles.FundAdmin);
        Assert.Equal(AccountResult.Saved, service.UpdateAccount(admin.Id, admin.Version, CourseRoles.Member, true));
        Assert.Equal(AccountResult.Saved, service.CreateAdministrator("مدیر جایگزین نمونه", "replacement.demo", CourseRoles.FundAdmin));
        Assert.Equal(AccountResult.DuplicateUserName, service.CreateAdministrator("نمونه", "replacement.demo", CourseRoles.FinancialAdmin));
        Assert.Single(store.Data.Events, x => x.Kind == "AccountCreated");
        Assert.Single(store.Data.Events, x => x.Kind == "AccountUpdated" && x.PreviousRole == CourseRoles.FundAdmin);
        Assert.Contains(service.Samples, x => x.Id == admin.Id);
        service.Logout();
        Assert.Equal(AccountResult.Saved, service.Login("replacement.demo", "replacement.demo"));
        Assert.Equal("/Account/Manage/AcceptFundDocuments", service.StartPath);
    }

    [Fact]
    public void AdministratorRoleDoesNotEraseOwnedEmployeeAccess()
    {
        var (service, _, _) = World();
        Ready(service, CourseRoles.SuperAdmin);
        var old = service.Samples.Single(x => x.Role == CourseRoles.FundAdmin);
        var member = service.Samples.First(x => x.Role == CourseRoles.Member && x.IsActive);
        Assert.Equal(AccountResult.Saved, service.UpdateAccount(old.Id, old.Version, CourseRoles.Member, true));
        Assert.Equal(AccountResult.Saved, service.UpdateAccount(member.Id, member.Version, CourseRoles.FundAdmin, true));
        service.Logout();
        Assert.Equal(AccountResult.Saved, service.Login(member.UserName, member.UserName));
        service.AcceptDocuments(true);
        Assert.Equal(AccountResult.Saved, service.ChangePassword(member.UserName, "linked-test-only", "linked-test-only"));
        Assert.Equal(member.EmployeeId, service.Current!.EmployeeId);
        Assert.True(service.Access("/employee").Allowed);
        Assert.True(service.Access("/admin").Allowed);
        Assert.False(service.Access("/financial-admin").Allowed);
    }

    [Fact]
    public void BulkChangesAreAtomicAndStaleCommandsDoNotOverwrite()
    {
        var (service, store, _) = World();
        var self = Ready(service, CourseRoles.SuperAdmin);
        var member = service.Samples.First(x => x.Role == CourseRoles.Member && x.IsActive);
        var before = store.Data.Events.Count;
        Assert.Equal(AccountResult.Forbidden, service.SetActive(new Dictionary<Guid, long> { [member.Id] = member.Version, [self.Id] = self.Version }, false));
        Assert.True(store.Data.Accounts.Single(x => x.Id == member.Id).IsActive);
        Assert.Equal(before, store.Data.Events.Count);
        Assert.Equal(AccountResult.Conflict, service.SetActive(new Dictionary<Guid, long> { [member.Id] = member.Version - 1 }, false));
        Assert.Equal(AccountResult.Saved, service.SetActive(new Dictionary<Guid, long> { [member.Id] = member.Version }, false));
        Assert.Equal(AccountResult.Conflict, service.UpdateAccount(member.Id, member.Version, member.Role, true));
        Assert.Equal(AccountResult.Conflict, service.ResetPassword(member.Id, member.Version, "new-demo", "new-demo"));
        var changed = store.Data.Accounts.Single(x => x.Id == member.Id);
        Assert.Equal(member.EmployeeId, changed.EmployeeId);
        Assert.Equal(member.InitialShareRials, changed.InitialShareRials);
        Assert.Equal(member.Role, changed.Role);
        Assert.Equal(AccountResult.Saved, service.SetActive(new Dictionary<Guid, long> { [member.Id] = changed.Version }, true));
        Assert.Equal(before + 2, store.Data.Events.Count);
    }

    [Fact]
    public void ResetPreservesDisabledStateRoleAcceptanceAndMemberLink()
    {
        var (service, store, _) = World();
        Ready(service, CourseRoles.SuperAdmin);
        var inactive = service.Samples.Single(x => !x.IsActive);
        Assert.Equal(AccountResult.Saved, service.ResetPassword(inactive.Id, inactive.Version, "reset-demo-only", "reset-demo-only"));
        var current = store.Data.Accounts.Single(x => x.Id == inactive.Id);
        Assert.False(current.IsActive);
        Assert.Equal(inactive.EmployeeId, current.EmployeeId);
        Assert.Equal(inactive.Role, current.Role);
        Assert.Equal(inactive.DocumentsAcceptedAtUtc, current.DocumentsAcceptedAtUtc);
        Assert.DoesNotContain("reset-demo-only", JsonSerializer.Serialize(store.Data), StringComparison.Ordinal);
        service.Logout();
        Assert.Equal(AccountResult.InvalidLogin, service.Login(inactive.UserName, "reset-demo-only"));
    }

    [Fact]
    public void ReactivationClearsFailureCountersWithoutChangingPasswordOrRole()
    {
        var (service, store, _) = World();
        var member = service.Samples.First(x => x.Role == CourseRoles.Member && x.IsActive);
        for (var i = 0; i < 5; i++) service.Login(member.UserName, "wrong");
        Ready(service, CourseRoles.SuperAdmin);
        Assert.Equal(AccountResult.Saved, service.SetActive(new Dictionary<Guid, long> { [member.Id] = member.Version }, true));
        var current = store.Data.Accounts.Single(x => x.Id == member.Id);
        Assert.Equal(0, current.FailedAttempts);
        Assert.Null(current.LockedUntilUtc);
        Assert.Equal(member.Role, current.Role);
        Assert.True(store.VerifyPassword(member.Id, member.UserName));
    }

    [Fact]
    public void DifferentCircuitsNeverShareMutationsOrCredentialState()
    {
        var template = Template();
        var first = new JsonCourseAccountStore(template);
        var second = new JsonCourseAccountStore(template);
        var member = first.Data.Accounts[3];
        first.SetPassword(member.Id, "changed-in-one-world");
        member.IsActive = false;
        Assert.True(second.Data.Accounts[3].IsActive);
        Assert.True(template.Accounts[3].IsActive);
        Assert.True(second.VerifyPassword(member.Id, member.UserName));
        Assert.False(second.VerifyPassword(member.Id, "changed-in-one-world"));
    }

    [Fact]
    public void InvalidSeedCannotCreateDuplicateOrPrivilegedUninitializedAccounts()
    {
        var data = Template();
        data.Accounts[3].Role = CourseRoles.FundAdmin;
        Assert.Throws<InvalidDataException>(() => new JsonCourseAccountStore(data));
        data = Template(); data.Accounts[0].RequiresPasswordChange = false;
        Assert.Throws<InvalidDataException>(() => new JsonCourseAccountStore(data));
    }

    [Fact]
    public async Task GateDoesNotRenderProtectedChildForAnonymousOrWrongRole()
    {
        var (service, _, _) = World();
        Assert.DoesNotContain("PRIVATE-TARGET", await RenderGate(service, "/super-admin/users"), StringComparison.Ordinal);
        Ready(service, CourseRoles.Member);
        Assert.DoesNotContain("PRIVATE-TARGET", await RenderGate(service, "/super-admin/users"), StringComparison.Ordinal);
        Assert.Contains("PRIVATE-TARGET", await RenderGate(service, "/employee"), StringComparison.Ordinal);
    }
    private static async Task<string> RenderGate(CourseAccountService service, string path)
    {
        var services = new ServiceCollection();
        services.AddLogging(); services.AddLocalization(); services.AddSingleton(service);
        var members = UniversityLoanFund.Infrastructure.Members.JsonCourseMemberData.LoadSeed(Path.Combine(AppContext.BaseDirectory, "Data/members.json"), Template());
        var shares = UniversityLoanFund.Infrastructure.Shares.JsonCourseShareData.LoadSeed(Path.Combine(AppContext.BaseDirectory, "Data/shares.json"), members);
        services.AddSingleton(new UniversityLoanFund.Application.Shares.CourseShareService(shares, members, service, TimeProvider.System));
        services.AddSingleton<NavigationManager>(new TestNavigation(path));
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        return await renderer.Dispatcher.InvokeAsync(async () =>
        {
            RenderFragment child = builder => builder.AddContent(0, "PRIVATE-TARGET");
            var result = await renderer.RenderComponentAsync<CourseRouteGate>(ParameterView.FromDictionary(
                new Dictionary<string, object?> { ["ChildContent"] = child }));
            return result.ToHtmlString();
        });
    }
    private sealed class TestNavigation : NavigationManager
    {
        public TestNavigation(string path) => Initialize("http://localhost:5296/", "http://localhost:5296" + path);
    }
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 11, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
