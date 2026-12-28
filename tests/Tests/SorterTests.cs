using FileOrganizer.Core;

namespace FileOrganizer.Tests;

public class SorterTests
{
    private static FileFacts Doc(string name, string text = "") => new(name, FileKind.Document, text);

    private static string Place(FileFacts file, int threshold = 80, CourseCatalog? courses = null)
    {
        var (outcome, path, _) = new Sorter(courses ?? CourseCatalog.Empty).Suggest(file).Decide(threshold);
        return outcome == Outcome.Sorted ? string.Join('/', path) : outcome.ToString();
    }

    [Fact]
    public void Same_name_different_contents_go_to_different_places()
    {
        var calculus = Doc("notes.txt", "Calculus: the integral of a derivative. Integration by parts. A theorem and its proof.");
        var movies = Doc("notes.txt", "My watchlist. Movies to see: a film directed by Robin Example, then more films.");
        Assert.Equal("Education/Mathematics", Place(calculus));
        Assert.Equal("Entertainment/Movies", Place(movies));
    }

    [Fact]
    public void Course_codes_are_learned_and_linked_to_their_short_names()
    {
        var spec = Doc("Baking7Z_BAKING9876.docx", "Baking 7Z (BAKING9876). Learning outcomes. Semester 1. Assessment.");
        var handout = Doc("7Z handout.pdf", "Lecture 1, then a quiz.");
        var courses = CourseCatalog.Learn([spec, handout]);
        Assert.Equal(new Course("BAKING9876", "Baking 7Z"), Assert.Single(courses.Courses));
        Assert.Equal("University/Baking 7Z", Place(spec, courses: courses));
        Assert.Equal("University/Baking 7Z", Place(handout, courses: courses));
    }

    [Fact]
    public void Codes_outside_course_material_are_not_courses()
    {
        Assert.Empty(CourseCatalog.Learn([Doc("a.txt", "Order ABCD1234 shipped"), Doc("b.txt", "Order ABCD1234 arrived")]).Courses);
    }

    [Fact]
    public void A_short_course_name_alone_is_not_enough()
    {
        var spec = Doc("Baking7Z_BAKING9876.docx", "Baking 7Z BAKING9876 lecture coursework semester");
        Assert.Equal("Unsure", Place(Doc("Flat 7Z.pdf", "Hello from the building."), courses: CourseCatalog.Learn([spec])));
    }

    [Theory]
    [InlineData("Moodle quiz about the semester lectures. Maths.", "University/Mathematics")]
    [InlineData("Moodle quiz about the semester lectures. MATH9876.", "University/Mathematics")]
    [InlineData("Moodle quiz about the semester lectures. Python.", "University/Programming")]
    [InlineData("Moodle quiz about the semester lectures. Maths and programming.", "University")]
    [InlineData("Moodle quiz about the semester lectures.", "University")]
    [InlineData("Maths.", "Unsure")]
    public void One_clear_word_names_the_subject_of_study_material(string text, string expected) =>
        Assert.Equal(expected, Place(Doc("a.pdf", text)));

    [Fact]
    public void Several_courses_in_one_subject_go_to_the_subject()
    {
        var courses = CourseCatalog.Learn([Doc("MATH9871.pdf", "Lecture, semester"), Doc("MATH9872.pdf", "Lecture, semester")]);
        Assert.Equal("University/Mathematics", Place(Doc("a.pdf", "Semester 1 lectures: MATH9871, MATH9872. MATH9871 and MATH9872 exam."), courses: courses));
    }

    // Made-up courses, each with what its files are about.
    [Theory]
    [InlineData("MATHS9871", "Maths 7A", "Nothing to see.", "University/Mathematics/Maths 7A")]
    [InlineData("MATHS9017", null, "Nothing to see.", "University/Mathematics/MATHS9017")]
    [InlineData("PROG9871", null, "Nothing to see.", "University/Programming/PROG9871")]
    [InlineData("COMP9871", null, "Python and Java, with an arraylist and a hashmap.", "University/Programming/COMP9871")]
    [InlineData("COMP9871", null, "Networks, cables, and routers.", "University/COMP9871")]
    [InlineData("COMP9871", null, "A theorem, a proof, a lemma, and a matrix.", "University/COMP9871")] // theory of computing isn't maths
    [InlineData("PHYSICS9871", "Physics 7A", "Calculus: an integral, a derivative, and a matrix.", "University/Physics 7A")] // uses maths, but isn't about it
    [InlineData("ZORB9871", null, "Calculus: an integral, a derivative, and a matrix.", "University/Mathematics/ZORB9871")]
    [InlineData("ZORB9871", null, "One integral.", "University/ZORB9871")]
    [InlineData("BAKING9876", "Baking 7Z", "Flour.", "University/Baking 7Z")]
    public void Courses_go_inside_their_subject(string code, string? label, string about, string expected)
    {
        var files = Enumerable.Range(1, 3).Select(i => Doc($"{code} {label} week {i}.pdf", $"Lecture notes, semester 1. {code} {label}. {about}")).ToArray();
        Assert.All(PlaceAll(files), p => Assert.Equal(expected, p));
    }

    [Fact]
    public void Two_courses_in_one_subject_leave_only_the_course_open()
    {
        var courses = CourseCatalog.Learn([Doc("MATHS9871 Maths 7A.pdf", "Lecture, semester"), Doc("MATHS9872 Maths 7B.pdf", "Lecture, semester")]);
        Assert.Equal("University/Mathematics", Place(Doc("MATHS9871 and MATHS9872.pdf", "Lecture, semester. Maths 7A, Maths 7B."), courses: courses));
        Assert.Equal("University/Mathematics/Maths 7B", Place(Doc("MATHS9872.pdf", "Lecture, semester"), courses: courses));
    }

    private static string[] PlaceAll(params FileFacts[] files) => new Sorter(CourseCatalog.Learn(files)).SuggestAll(files)
        .Select(s => s.Decide(80)).Select(d => d.Outcome == Outcome.Sorted ? string.Join('/', d.Path) : d.Outcome.ToString()).ToArray();

    [Fact]
    public void Numbered_slides_stay_together()
    {
        const string python = "Python source code, a compiler, and a traceback";
        Assert.All(PlaceAll(
            Doc("1_1_first.pptx", "Lecture, tutorial, semester. " + python),
            Doc("1_2_second.pptx", python),
            Doc("1_3_third.pptx", python)), p => Assert.Equal("University/Programming", p));
    }

    [Fact]
    public void An_unrelated_file_does_not_follow_the_set()
    {
        const string python = "Python source code, a compiler, and a traceback";
        var places = PlaceAll(
            Doc("1_1_first.pptx", "Lecture, tutorial, semester. " + python),
            Doc("1_2_second.pptx", python),
            Doc("1_3_invoice.pptx", "Invoice number, bill to, amount due, subtotal"));
        Assert.Equal(["University/Programming", "University/Programming", "Finance/Invoices"], places);
    }

    [Fact]
    public void A_vague_file_follows_only_when_at_least_two_others_agree()
    {
        const string invoice = "Invoice number, bill to, amount due, subtotal";
        Assert.Equal("Finance/Invoices", PlaceAll(
            Doc("7654321 - Acme part 1.pdf", invoice), Doc("7654321 - Acme part 2.pdf", invoice), Doc("7654321 - Acme cover.pdf", "Hello there"))[2]);
        Assert.Equal("Unsure", PlaceAll(
            Doc("7654321 - Acme part 1.pdf", invoice), Doc("7654321 - Acme cover.pdf", "Hello there"))[1]);
    }

    [Fact]
    public void A_slightly_unsure_file_follows_a_set_it_agrees_with()
    {
        var places = PlaceAll(
            Doc("Baking7Z_BAKING9876.docx", "Baking 7Z BAKING9876 lecture coursework semester"),
            Doc("7654321 - Dough quiz 7Z.pdf", "Scanned"), Doc("7654321 - Dough quiz 7Z b.pdf", "Scanned"),
            Doc("7654321 - Dough extra.pdf", "Baking 7Z. Baking 7Z.")); // only one clue of its own
        Assert.All(places, p => Assert.Equal("University/Baking 7Z", p));
    }

    [Fact]
    public void A_second_run_moves_nothing_once_courses_are_remembered()
    {
        FileFacts[] files =
        [
            Doc("Baking7Z_BAKING9876.docx", "Baking 7Z BAKING9876 lecture coursework semester"),
            Doc("7Z bread.pdf", "A theorem about dough, and its proof"),
            Doc("7Z cakes.pdf", "Hello there"),
        ];
        Assert.Equal(["University/Baking 7Z", "University/Baking 7Z", "Unsure"], PlaceAll(files));

        var courses = CourseCatalog.Learn(files).Courses;
        var left = files[2..];
        Assert.All(new Sorter(CourseCatalog.Learn(left, courses)).SuggestAll(left), s => Assert.Equal(Outcome.Unsure, s.Decide(80).Outcome));
        Assert.Equal(courses, CourseCatalog.Learn(files, courses).Courses);
    }

    [Fact]
    public void A_private_file_never_moves_with_a_set()
    {
        const string invoice = "Invoice number, bill to, amount due, subtotal";
        Assert.Equal("Private", PlaceAll(
            Doc("7654321 - Acme part 1.pdf", invoice), Doc("7654321 - Acme part 2.pdf", invoice), Doc("7654321 - Acme part 3.pdf", "password: example"))[2]);
    }

    [Fact]
    public void Names_that_only_look_related_are_not_sets()
    {
        Assert.Empty(SetFinder.Find([Doc("Robin Example recipe.pdf"), Doc("Robin Example letter.pdf")]));       // same person
        Assert.Empty(SetFinder.Find([Doc("Baking Class 7Y.pdf"), Doc("Baking Class 7Z.pdf")]));         // different courses
        Assert.Empty(SetFinder.Find([Doc("notes.txt"), Doc("notes (1).txt")]));                       // too generic
        Assert.Empty(SetFinder.Find([Doc("1_1_a.pptx"), Doc("1_2_b.pptx")]));                         // too few
        Assert.Single(SetFinder.Find([Doc("Part2BikeManual.pdf"), Doc("BikeManualPart3.pdf")]));
    }

    [Fact]
    public void Vague_files_are_left_alone() => Assert.Equal("Unsure", Place(Doc("final v2.pdf", "Hello there, see you soon."), 65));

    [Fact]
    public void Threshold_is_inclusive_and_falls_back_to_the_parent()
    {
        var s = new Suggestion(Doc("x"), ["A", "B"], [90, 80]);
        Assert.Equal(["A", "B"], s.Decide(80).Path);
        Assert.Equal(["A"], s.Decide(81).Path);
        Assert.Equal(["A"], s.Decide(90).Path);
        Assert.Equal(80, s.Decide(80).Score);
        Assert.Equal(90, s.Decide(81).Score); // the score of the folder used, not the deeper one
        Assert.Equal(Outcome.Unsure, s.Decide(91).Outcome);
    }

    [Fact]
    public void One_repeated_word_is_not_enough()
    {
        var story = Doc("story.pdf", "recipe recipe recipe recipe recipe");
        Assert.Equal("Unsure", Place(story));
        Assert.Equal("Recipes", Place(story, 65));
    }

    [Theory]
    [InlineData("Identity Card.pdf")]
    [InlineData("Driving Licence.pdf")]
    [InlineData("Visa.pdf")]
    public void Identity_documents_get_their_own_folder(string name)
    {
        Assert.Equal("Personal/ID Documents", Place(Doc(name)));
        Assert.Equal("Personal/ID Documents", Place(new(name.Replace(".pdf", ".jpg"), FileKind.Image)));
        Assert.Equal("Unsure", Place(Doc(name), 90));
    }

    [Fact]
    public void Identity_documents_are_found_by_their_details_too() => Assert.Equal("Personal/ID Documents",
        Place(Doc("letter.pdf", "Nationality: Example. Place of birth: Example. Date of issue: 1 May. Date of expiry: 2 May.")));

    [Fact]
    public void Names_shared_with_software_or_bank_cards_are_not_identity_documents()
    {
        Assert.Equal("Programming/JavaScript", Place(new("passport.js", FileKind.Code) { Language = "JavaScript" }));
        Assert.Equal("Finance/Bank Statements", Place(Doc("Visa card.pdf", "Bank statement. Opening balance. Closing balance.")));
    }

    [Theory]
    [InlineData("Finance/Bank Statements", "Bank statement. Opening balance. Closing balance. Sort code 00-00-00, account number 00000000")]
    [InlineData("Finance/Payslips", "Payslip. Gross pay. Net pay. Tax code.")]
    [InlineData("Finance/Invoices", "Invoice number, bill to, amount due. IBAN GB00 TEST 0000 0000 0000 00")]
    public void Pay_and_bank_files_are_sorted_without_repeating_details(string folder, string text)
    {
        var file = Doc("letter.pdf", text);
        Assert.Equal(folder, Place(file));
        Assert.DoesNotContain(new Sorter(CourseCatalog.Empty).Suggest(file).Reasons, r => r.Contains("00"));
    }

    [Fact]
    public void A_close_rival_lowers_the_score()
    {
        Assert.True(Sorter.Score(10, 0) > Sorter.Score(10, 9));
        Assert.Equal(0, Sorter.Score(0, 0));
    }

    [Theory]
    [InlineData("password: hunter2-example")]
    [InlineData("-----BEGIN RSA PRIVATE KEY-----")]
    [InlineData("Your recovery codes are below")]
    public void Secrets_stay_put_and_are_never_repeated(string text)
    {
        var s = new Sorter(CourseCatalog.Empty).Suggest(Doc("notes.txt", text + " invoice invoice number amount due"));
        Assert.Equal(Outcome.Private, s.Decide(0).Outcome);
        Assert.DoesNotContain(s.Reasons.Append(s.Sensitive!), r => r.Contains("hunter2") || r.Contains("0000"));
    }

    [Fact]
    public void Types_are_used_when_there_is_no_clear_subject()
    {
        Assert.Equal("Setups", Place(new("App Setup.exe", FileKind.Installer), 90));
        Assert.Equal("Zips", Place(new("stuff.zip", FileKind.Archive, "a.bin\nb.bin"), 90));
        Assert.Equal("Videos", Place(new("clip.mp4", FileKind.Video), 90));
        Assert.Equal("Unsure", Place(new("picture.jpg", FileKind.Image)));
    }
}
