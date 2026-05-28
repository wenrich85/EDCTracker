using MortgageLaw.EdcTracker.Models;

namespace MortgageLaw.EdcTracker.Data;

public static class WorkflowTemplates
{
    public static IReadOnlyList<TemplateStep> Uat() =>
    [
        new("request_credentials",      "Request lender credentials via Encompass Marketplace", 1, OwnerRole.MortgageLaw),
        new("await_credentials",        "Await lender credentials (Client ID/Secret, instance)", 2, OwnerRole.LenderAdmin),
        new("store_credentials",        "Store credentials and validate token acquisition",      3, OwnerRole.MortgageLaw),
        new("send_persona_instructions","Send lender persona/API user creation instructions",    4, OwnerRole.MortgageLaw),
        new("await_persona_creation",   "Await lender confirmation of persona/user creation",     5, OwnerRole.LenderAdmin),
        new("await_test_loan",          "Receive test loan number from lender",                   6, OwnerRole.LenderAdmin),
        new("pull_test_loan",           "Pull loan data and documents from Encompass",            7, OwnerRole.MortgageLaw),
        new("return_documents",         "Return generated documents to lender eFolder",           8, OwnerRole.MortgageLaw),
        new("build_custom_form",        "Build custom order form in Form Builder, export .empkg", 9, OwnerRole.MortgageLaw),
        new("deliver_form_package",     "Deliver .empkg to lender with install instructions",    10, OwnerRole.MortgageLaw),
        new("await_form_install",       "Lender installs form in their Encompass environment",   11, OwnerRole.LenderAdmin),
        new("await_loan_through_form",  "Lender sends a loan through the new form",               12, OwnerRole.LenderAdmin),
        new("verify_ml5_receipt",       "Confirm loan received and processed in ML5",            13, OwnerRole.MortgageLaw),
        new("signoff",                  "Environment sign-off and record completion",            14, OwnerRole.MortgageLaw),
    ];

    public static IReadOnlyList<TemplateStep> Production() =>
    [
        new("transition_from_uat",      "Verify UAT complete and lender ready for Production",     1, OwnerRole.MortgageLaw),
        new("request_credentials",      "Request lender Production credentials via Marketplace",   2, OwnerRole.MortgageLaw),
        new("await_credentials",        "Await lender Production credentials",                      3, OwnerRole.LenderAdmin),
        new("store_credentials",        "Store credentials and validate token acquisition",        4, OwnerRole.MortgageLaw),
        new("send_persona_instructions","Send lender persona/API user creation instructions",      5, OwnerRole.MortgageLaw),
        new("await_persona_creation",   "Await lender confirmation of persona/user creation",       6, OwnerRole.LenderAdmin),
        new("await_test_loan",          "Receive a Production test loan number from lender",        7, OwnerRole.LenderAdmin),
        new("pull_test_loan",           "Pull loan data and documents from Production Encompass",   8, OwnerRole.MortgageLaw),
        new("return_documents",         "Return generated documents to Production eFolder",         9, OwnerRole.MortgageLaw),
        new("import_form_into_prod",    "Import the existing custom form into Production",         10, OwnerRole.MortgageLaw),
        new("await_form_install",       "Lender installs form in Production",                      11, OwnerRole.LenderAdmin),
        new("await_loan_through_form",  "Lender sends a Production loan through the new form",     12, OwnerRole.LenderAdmin),
        new("verify_ml5_receipt",       "Confirm Production loan received and processed in ML5",   13, OwnerRole.MortgageLaw),
        new("signoff",                  "Production sign-off and go-live record",                 14, OwnerRole.MortgageLaw),
    ];
}
