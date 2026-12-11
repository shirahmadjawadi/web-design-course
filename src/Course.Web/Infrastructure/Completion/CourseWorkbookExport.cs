using UniversityLoanFund.Application.Completion;
using UniversityLoanFund.Infrastructure.Members;
namespace UniversityLoanFund.Infrastructure.Completion;
public sealed class CourseWorkbookExport:ICourseWorkbookExport{public byte[] Create(string[] headers,IEnumerable<string[]> rows)=>CourseMemberWorkbook.Export(headers,rows);}
