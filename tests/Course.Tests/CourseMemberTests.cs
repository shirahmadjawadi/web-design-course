using UniversityLoanFund.Application.Accounts;
using UniversityLoanFund.Application.Members;
using UniversityLoanFund.Domain.Accounts;
using UniversityLoanFund.Domain.Members;
using UniversityLoanFund.Infrastructure.Accounts;
using UniversityLoanFund.Infrastructure.Members;
using UniversityLoanFund.Infrastructure.Shares;
using UniversityLoanFund.Application.Shares;

namespace Course.Tests;

public sealed class CourseMemberTests
{
    private static (CourseAccountService Accounts, CourseMemberService Members, CourseMemberData Data, JsonCourseAccountStore Store) World()
    {
        var seed = JsonCourseAccountStore.LoadSeed(Path.Combine(AppContext.BaseDirectory, "Data/accounts.json"));
        var store = new JsonCourseAccountStore(seed);
        var data = JsonCourseMemberData.LoadSeed(Path.Combine(AppContext.BaseDirectory, "Data/members.json"), seed);
        var time = TimeProvider.System;
        var accounts = new CourseAccountService(store, time);
        var shares = new CourseShareService(JsonCourseShareData.LoadSeed(Path.Combine(AppContext.BaseDirectory, "Data/shares.json"), data), data, accounts, time);
        return (accounts, new(data, accounts, store, time, shares), data, store);
    }
    private static void Ready(CourseAccountService accounts, string role)
    {
        var sample = accounts.Samples.First(x => x.IsActive && x.Role == role);
        Assert.Equal(AccountResult.Saved, accounts.Login(sample.UserName, sample.UserName));
        Assert.Equal(AccountResult.Saved, accounts.AcceptDocuments(true));
        Assert.Equal(AccountResult.Saved, accounts.ChangePassword(sample.UserName, "course-member-test", "course-member-test"));
    }
    private static MemberInput Input(string suffix = "four", string code = "0007") => new()
    {
        FirstName = "عضو", LastName = "نمونه چهار", PersonnelCode = code, UserName = "member." + suffix
    };

    [Fact]
    public void RegistrationCreatesLinkedAccountAndRejectsInvalidOrDuplicateDataBeforeChanges()
    {
        var (accounts, members, data, store) = World();
        Assert.False(members.Create(Input()).Saved);
        Ready(accounts, CourseRoles.FundAdmin);
        var input = Input(); input.MembershipYear = "1400";
        Assert.False(members.Create(input).Saved);
        Assert.Equal(3, data.Members.Count);
        input.MembershipYear = ""; input.UserName = "admin.demo";
        Assert.False(members.Create(input).Saved);
        input.UserName = "member.four";
        var result = members.Create(input);
        Assert.True(result.Saved);
        var member = members.Find(result.MemberId!.Value)!;
        var account = store.Data.Accounts.Single(x => x.Id == member.AccountId);
        Assert.Equal(member.Id, account.EmployeeId);
        Assert.Equal(CourseRoles.Member, account.Role);
        Assert.True(account.RequiresPasswordChange);
        Assert.Equal(20_000_000L, member.InitialShareRials);
        Assert.Equal(0L, members.ApprovedOpeningRials(member.Id));
        Assert.False(members.Create(input).Saved);
        Assert.Single(store.Data.Events, x => x.Kind == "MemberAccountCreated");
    }

    [Fact]
    public void OwnProfileIsIsolatedAndUserNameChangePreservesPasswordAndHistory()
    {
        var (accounts, members, data, store) = World();
        Ready(accounts, CourseRoles.Member);
        var own = members.Own!;
        var other = data.Members.First(x => x.Id != own.Id);
        Assert.Null(members.Find(other.Id));
        Assert.False(members.Update(other.Id, other.Version, Input()).Saved);
        var input = Input(); input.UserName = "member.renamed"; input.FirstName = "نام جایگزین";
        Assert.True(members.Update(own.Id, own.Version, input).Saved);
        Assert.Equal(own.FirstName, members.Own!.FirstName);
        Assert.True(store.VerifyPassword(own.AccountId, "course-member-test"));
        Assert.Single(members.History(own.Id));
        Assert.False(members.Update(own.Id, own.Version, input).Saved);
        accounts.Logout();
        Assert.Equal(AccountResult.InvalidLogin, accounts.Login(own.UserName, "course-member-test"));
        Assert.Equal(AccountResult.Saved, accounts.Login("member.renamed", "course-member-test"));
    }

    [Fact]
    public void ImportCanBeCorrectedAndConfirmedOnceWithoutPartialRows()
    {
        var (accounts, members, data, _) = World();
        Ready(accounts, CourseRoles.FundAdmin);
        var invalid = Input("five", "0008"); invalid.FirstName = "invalid";
        members.StartPreview([Input(), invalid]);
        Assert.False(members.CanConfirmImport);
        Assert.False(members.ConfirmImport().Saved);
        Assert.Equal(3, data.Members.Count);
        members.PreviewRows[1].Input.FirstName = "عضو";
        members.RevalidatePreview();
        Assert.True(members.CanConfirmImport);
        Assert.True(members.ConfirmImport().Saved);
        Assert.Equal(5, data.Members.Count);
        Assert.False(members.ConfirmImport().Saved);
        members.StartPreview([Input("six", "0009")]);
        accounts.Logout();
        Assert.Empty(members.PreviewRows);
        Assert.False(members.ConfirmImport().Saved);
    }

    [Fact]
    public void ImportEnrichesMissingEmailWithoutReplacingExistingIdentity()
    {
        var (accounts, members, data, store) = World();
        Ready(accounts, CourseRoles.FundAdmin);
        var existing = data.Members[0];
        var account = store.Data.Accounts.Single(x => x.Id == existing.AccountId);
        var input = new MemberInput { PersonnelCode = existing.PersonnelCode, FirstName = existing.FirstName,
            LastName = existing.LastName, UserName = account.UserName, Email = "member.one@example.invalid" };
        members.StartPreview([input]);
        Assert.True(members.ConfirmImport().Saved);
        Assert.Equal(3, data.Members.Count);
        Assert.Equal(input.Email, existing.Email);
        Assert.Single(data.ProfileChanges);
        input.FirstName = "نام جایگزین";
        members.StartPreview([input]);
        Assert.False(members.ConfirmImport().Saved);
        Assert.Equal("عضو", existing.FirstName);
    }

    [Fact]
    public void OpeningProposalHasNoEffectBeforeFinancialDecisionAndCannotBeDecidedTwice()
    {
        var (accounts, members, data, _) = World();
        Ready(accounts, CourseRoles.FundAdmin);
        var input = Input(); input.OpeningBalanceRials = "15000000";
        var created = members.Create(input);
        Assert.True(created.Saved);
        var proposal = Assert.Single(data.OpeningProposals);
        Assert.Equal(0L, members.ApprovedOpeningRials(created.MemberId!.Value));
        Assert.False(members.DecideOpening(proposal.Id, true, "").Saved);
        accounts.Logout(); Ready(accounts, CourseRoles.FinancialAdmin);
        Assert.False(members.Create(Input()).Saved);
        Assert.False(members.DecideOpening(proposal.Id, false, "").Saved);
        Assert.True(members.DecideOpening(proposal.Id, true, "").Saved);
        Assert.False(members.DecideOpening(proposal.Id, true, "").Saved);
        Assert.Single(data.OpeningDecisions);
        Assert.Equal(15_000_000L, Assert.Single(data.OpeningProposals).AmountRials);
        accounts.Logout();
        Assert.Equal(AccountResult.Saved, accounts.Login(input.UserName, input.UserName));
        Assert.Equal(AccountResult.Saved, accounts.AcceptDocuments(true));
        Assert.Equal(AccountResult.Saved, accounts.ChangePassword(input.UserName, "new-member-test", "new-member-test"));
        Assert.Equal(15_000_000L, members.ApprovedOpeningRials(created.MemberId.Value));
    }

    [Fact]
    public void MembershipEvidenceIsAppendOnlyAndRequiresAuthorizedReason()
    {
        var (accounts, members, data, _) = World();
        var id = data.Members[0].Id;
        Ready(accounts, CourseRoles.SuperAdmin);
        Assert.False(members.RecordMembership(id, "1400", "1", "1", "سند نمونه", false).Saved);
        Assert.Equal(AccountResult.Saved, accounts.SetPersonnelCodeRequired(false));
        accounts.Logout(); Ready(accounts, CourseRoles.FundAdmin);
        Assert.False(members.PersonnelCodeRequired);
        Assert.False(members.RecordMembership(id, "1400", "1", "1", "", false).Saved);
        Assert.True(members.RecordMembership(id, "1400", "1", "1", "سند نمونه", false).Saved);
        var original = Assert.Single(data.MembershipEvidence);
        Assert.False(members.RecordMembership(id, "1401", "1", "1", "سند تازه", false).Saved);
        Assert.True(members.RecordMembership(id, "1399", "1", "1", "سند قدیمی‌تر", false).Saved);
        Assert.Contains(original, data.MembershipEvidence);
        Assert.Equal(2, data.MembershipEvidence.Count);
        Assert.False(members.RecordMembership(id, "", "", "", "معافیت", true).Saved);
        var input = Input(); input.PersonnelCode = "";
        Assert.True(members.Create(input).Saved);
    }

    [Fact]
    public void WorkbookTemplateUsesActualXlsxAndIndependentMemberScopes()
    {
        var workbook = new CourseMemberWorkbook();
        var bytes = workbook.Template();
        Assert.Equal((byte)'P', bytes[0]); Assert.Equal((byte)'K', bytes[1]);
        var row = Assert.Single(workbook.Read(bytes));
        Assert.Equal("0007", row.PersonnelCode);
        Assert.Equal("member.four", row.UserName);
        Assert.Throws<InvalidDataException>(() => workbook.Read([]));
        var (_, _, data, _) = World();
        var clone = JsonCourseMemberData.Clone(data);
        clone.Members[0].FirstName = "تغییر نمونه";
        Assert.NotEqual(clone.Members[0].FirstName, data.Members[0].FirstName);
    }
}
