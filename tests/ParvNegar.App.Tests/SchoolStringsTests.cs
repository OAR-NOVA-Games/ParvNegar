using System;
using System.Linq;
using System.Reflection;
using ParvNegar.App.ViewModels;
using ParvNegar.Application.School;
using ParvNegar.Application.Security;
using ParvNegar.Domain;
using ParvNegar.Tests.Shared;
using Xunit;

namespace ParvNegar.App.Tests
{
    public class SchoolStringsTests
    {
        public SchoolStringsTests() { TestEnvironment.AssertExpectedArchitecture(); }

        private static readonly string Fallback = Strings.School("no.such.code");

        [Fact]
        public void Every_school_error_and_period_rule_has_its_own_Persian_message()
        {
            var codes = typeof(SchoolErrors).GetFields(BindingFlags.Public | BindingFlags.Static).Select(f => (string)f.GetValue(null))
                .Where(c => c != SchoolErrors.Storage)
                .Concat(new[] { AssessmentPeriodRules.ErrorName, AssessmentPeriodRules.ErrorRange, AssessmentPeriodRules.ErrorOutsideYear, AssessmentPeriodRules.ErrorOverlap });
            foreach (var c in codes) Assert.NotEqual(Fallback, Strings.School(c));
        }

        [Fact]
        public void Every_promotion_conflict_and_new_permission_is_named()
        {
            foreach (var f in typeof(PromotionPlanner).GetFields(BindingFlags.Public | BindingFlags.Static).Where(f => f.Name.StartsWith("Conflict", StringComparison.Ordinal)))
                Assert.NotEqual("نامشخص", Strings.Conflict((string)f.GetValue(null)));
            foreach (var p in new[] { Permissions.StudentIdentifierView, Permissions.StudentSensitiveView, Permissions.StudentSensitiveEdit })
                Assert.NotEqual(p, Strings.PermissionName(p));
            foreach (PromotionDecision d in Enum.GetValues(typeof(PromotionDecision))) Assert.NotEqual(d.ToString(), Strings.DecisionName(d));
        }

        [Fact]
        public void Customer_facing_strings_use_Persian_yeh_and_kaf_only()
        {
            foreach (var f in typeof(Strings).GetFields(BindingFlags.Public | BindingFlags.Static).Where(f => f.FieldType == typeof(string)))
            {
                var s = (string)f.GetValue(null) ?? "";
                Assert.False(s.IndexOf('ي') >= 0 || s.IndexOf('ك') >= 0 || s.IndexOf('ى') >= 0, f.Name);
            }
        }

        [Theory]
        [InlineData("1405/07/01", 2026, 9, 23)]
        [InlineData("۱۴۰۶/۰۳/۳۱", 2027, 6, 21)]
        [InlineData("1405-10-01", 2026, 12, 22)]
        public void Solar_dates_parse_with_Persian_or_Latin_digits(string text, int y, int m, int d)
        {
            Assert.Equal(new DateTime(y, m, d), SchoolPageBase.ParseSolar(text));
            Assert.Equal(new DateTime(y, m, d), SchoolPageBase.ParseSolar(SchoolPageBase.FormatSolar(new DateTime(y, m, d))));
        }

        [Theory]
        [InlineData("")]
        [InlineData("1405/13/01")]
        [InlineData("1405/07")]
        [InlineData("abcd/ef/gh")]
        public void Invalid_solar_dates_are_refused(string text) => Assert.Null(SchoolPageBase.ParseSolar(text));
    }
}
