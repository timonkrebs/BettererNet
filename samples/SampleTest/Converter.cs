using System.Linq;
using BettererNet;
using NetArchTest.Rules;

namespace SampleTest
{
    public static class Converter
    {
        public static BettererResult ToBetterer(this TestResult testResult)
        {
            var result = new BettererResult();
            result.FailingTypeNames.AddRange(
                testResult.FailingTypes?.Select(t => t.ReflectionType?.FullName ?? t.FullName)
                ?? Enumerable.Empty<string>());

            return result;
        }
    }
}