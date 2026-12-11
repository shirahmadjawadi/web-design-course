namespace UniversityLoanFund.Application.Completion;
public interface ICourseWorkbookExport{byte[] Create(string[] headers,IEnumerable<string[]> rows);}
