using UniversityLoanFund.Domain.Completion;
using UniversityLoanFund.Domain.Contributions;
using UniversityLoanFund.Domain.Members;

namespace UniversityLoanFund.Application.Completion;

public static class CourseFinance
{
    public static bool Reversed(CourseDemoData? demo,string kind,Guid id)=>demo?.Reversals.Any(x=>x.Kind==kind&&x.TargetId==id)==true;
    public static long Contributions(CourseContributionData data,Guid memberId,CourseDemoData? demo)=>data.Items.Where(x=>x.MemberId==memberId).Sum(item=>
        data.Finalizations.Any(f=>f.Decisions.Any(d=>d.ItemId==item.Id&&d.Paid))&&!Reversed(demo,"Contribution",item.Id)?item.AmountRials:
        data.LatePayments.Any(p=>p.ItemId==item.Id&&!Reversed(demo,"LateContribution",p.Id))?item.AmountRials:0);
    public static long Balance(CourseMemberData members,CourseContributionData data,Guid memberId,CourseDemoData? demo)
    {
        var opening=members.OpeningProposals.Where(x=>x.MemberId==memberId&&members.OpeningDecisions.Any(d=>d.ProposalId==x.Id&&d.Approved)).Sum(x=>x.AmountRials);
        var adjustments=demo?.Adjustments.Where(x=>x.MemberId==memberId).Sum(x=>x.Direction=="Credit"?x.AmountRials:-x.AmountRials)??0;
        return checked(checked(Contributions(data,memberId,demo)+opening)+adjustments);
    }
}
