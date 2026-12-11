using System.Xml.Linq;
using Microsoft.AspNetCore.DataProtection.Repositories;

namespace UniversityLoanFund.Infrastructure.Content;

// Even the framework's key warm-up service must stay away from shared profile keys.
internal sealed class CourseKeyRepository : IXmlRepository
{
    private readonly List<XElement> elements = [];
    public IReadOnlyCollection<XElement> GetAllElements()
    {
        lock (elements) return elements.Select(x => new XElement(x)).ToArray();
    }
    public void StoreElement(XElement element, string friendlyName)
    {
        lock (elements) elements.Add(new XElement(element));
    }
}
