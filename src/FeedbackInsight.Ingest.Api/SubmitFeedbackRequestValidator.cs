namespace FeedbackInsight.Ingest.Api;

public static class SubmitFeedbackRequestValidator
{
    // Mirrors the column sizes in FeedbackInsight.Data.
    public const int MaxTextLength = 4000;
    public const int MaxSourceLength = 50;
    public const int MaxCustomerRefLength = 100;

    public static Dictionary<string, string[]> Validate(SubmitFeedbackRequest request)
    {
        var errors = new Dictionary<string, string[]>();

        Require(errors, nameof(request.Text), request.Text, MaxTextLength);
        Require(errors, nameof(request.Source), request.Source, MaxSourceLength);

        if (request.CustomerRef?.Trim().Length > MaxCustomerRefLength)
        {
            errors[nameof(request.CustomerRef)] = [$"Must be at most {MaxCustomerRefLength} characters."];
        }

        return errors;
    }

    private static void Require(Dictionary<string, string[]> errors, string field, string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            errors[field] = ["Required."];
        }
        else if (value.Trim().Length > maxLength)
        {
            errors[field] = [$"Must be at most {maxLength} characters."];
        }
    }
}
