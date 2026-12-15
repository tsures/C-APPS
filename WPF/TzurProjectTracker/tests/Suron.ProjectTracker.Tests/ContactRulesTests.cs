using Microsoft.VisualStudio.TestTools.UnitTesting;
using Suron.ProjectTracker.Models;

namespace Suron.ProjectTracker.Tests;

[TestClass]
public sealed class ContactRulesTests
{
    [TestMethod]
    public void Validate_RequiresFullName()
    {
        Assert.IsNotNull(ContactRules.Validate(new ContactRecord { FullName = "  " }));
    }

    [TestMethod]
    public void Validate_AcceptsEmptyOrWellFormedEmail()
    {
        Assert.IsNull(ContactRules.Validate(new ContactRecord { FullName = "Test" }));
        Assert.IsNull(ContactRules.Validate(new ContactRecord { FullName = "Test", EmailAddress = "user@example.com" }));
    }

    [TestMethod]
    public void Validate_RejectsMalformedEmail()
    {
        Assert.IsNotNull(ContactRules.Validate(new ContactRecord { FullName = "Test", EmailAddress = "not-an-email" }));
    }
}
