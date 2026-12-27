namespace FileOrganizer.Core;

/// <summary>A word or phrase that points to a category. Higher weight means stronger evidence.</summary>
public readonly record struct Term(string Phrase, double Weight);

public sealed record Category(string Name, Term[] Terms, params Category[] Children);

/// <summary>Built-in categories. Weights are starting guesses, not measured values.</summary>
public static class Categories
{
    /// <summary>Code file extensions, and the folder name used for each language.</summary>
    public static readonly IReadOnlyDictionary<string, string> CodeLanguages = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        [".java"] = "Java", [".py"] = "Python", [".cs"] = "C#", [".js"] = "JavaScript", [".ts"] = "TypeScript",
        [".c"] = "C", [".cpp"] = "C++", [".rs"] = "Rust", [".go"] = "Go", [".kt"] = "Kotlin", [".hs"] = "Haskell",
    };

    // Terms are written as "phrase:weight" to keep the lists readable. Phrases must be lowercase.
    private static Term[] T(string list) => list
        .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
        .Select(t => t.Split(':'))
        .Select(p => new Term(p[0], double.Parse(p[1], System.Globalization.CultureInfo.InvariantCulture)))
        .ToArray();

    public static readonly Term[] University = T("""
        lecture:3, lectures:3, lecturer:3, tutorial:2, coursework:4, learning outcomes:4, semester:3,
        course specification:5, past paper:4, degree exam:5, exam:2, examination:2, assessment:2, assignment:2,
        problem sheet:4, exercise sheet:4, moodle:5, university:2, school of:2, student:1,
        students:1, student id:2, submission:1, feedback:1, quiz:2, revision:2,
        office hours:3, seminar:2, module:1, lab:1, undergraduate:3, syllabus:3, dissertation:4,
        marking scheme:3, slides:1, solutions:1
        """);

    /// <summary>Subjects sit under University for course material, or stand alone otherwise.</summary>
    public static readonly Category Mathematics = new("Mathematics", T("""
        theorem:3, lemma:3, proof:2, corollary:3, matrix:2, matrices:2, eigenvalue:3, eigenvalues:3, eigenvector:3,
        vector space:3, linear map:3, integral:3, integration:2, derivative:3, derivatives:2, calculus:4, algebra:3,
        polynomial:2, differential equation:3, discrete mathematics:4, mathematics:3, maths:3, probability:2
        """));

    public static readonly Category Programming = new("Programming", T("""
        programming:3, java:3, python:3, javascript:3, object oriented:4, public class:3, public static void:3,
        interface:2, interfaces:2, arraylist:3, hashmap:3, inheritance:2, polymorphism:3, compiler:3, algorithm:1,
        traceback:4, stack trace:4, source code:3, import java:3, exception:2, collections:1, packages:1, github:2
        """));

    /// <summary>Apps and sites a screenshot can come from, known by the words they show on screen. Used only for pictures.</summary>
    public static readonly Category[] Screens =
    [
        new("Twitter", T("""
            twitter:4, tweet:4, tweets:3, retweet:4, retweets:4, repost:4, reposts:4, reposted:4, replying to:3, who to follow:5,
            post your reply:6, what is happening:4, what s happening:4, quote:1, quotes:2, bookmarks:2, likes:1, views:1,
            for you:2, following:1, followers:1, relevant people:4, x com:4
            """)),
        new("YouTube", T("""
            youtube:4, subscribe:3, subscribed:3, subscribers:4, watch later:4, up next:2, skip ad:4, skip ads:4, views:1, shorts:2,
            subscriptions:3, watch history:3, live chat:2, add a comment:1, thanks:1, premiered:3
            """)),
        new("Discord", T("""
            discord:4, direct messages:4, find or start a conversation:6, voice connected:6, nitro:3, add friends:2, voice channels:5,
            text channels:5, server boost:4, server boosts:4, message requests:2, play together:1, members:1
            """)),
        new("Reddit", T("""
            reddit:4, subreddit:5, upvote:4, upvotes:4, upvoted:4, downvote:4, karma:3, crosspost:4, join the conversation:4,
            sort by best:4, more replies:3, share:1, comments:1, award:1, op:1
            """)),
        new("Instagram", T("""
            instagram:5, liked by:4, view all comments:4, reels:4, your story:4, suggested for you:3, followers:2, following:1,
            add a comment:2, posts:1
            """)),
        new("TikTok", T("tiktok:5, original sound:5, for you:2, following:1, add comment:3, duet:3, stitch:2")),
        new("WhatsApp", T("""
            whatsapp:5, type a message:4, end to end encrypted:4, last seen:4, last seen today:3, voice call:2, video call:2,
            this message was deleted:4, you deleted this message:4, tap to retry:2
            """)),
        new("Twitch", T("twitch:5, stream chat:5, send a message:2, followed channels:5, recommended channels:4, viewers:3, streaming:1")),
        new("Shopping", T("""
            add to basket:6, add to cart:6, add to bag:6, buy now:5, free delivery:4, free shipping:4, in stock:3, out of stock:3,
            checkout:3, your basket:4, your cart:4, customer reviews:4, sold by:3, returns:1, delivery:1, add to wishlist:4
            """)),
        new("Chats", T("typing:1, delivered:1, seen:1, new messages:2, mute:1, reply:1")),
        new("AI Chats", T("chatgpt:5, claude:3, gemini:2, copilot:2, ask anything:4, new chat:4, regenerate:3, can make mistakes:5, how can i help you today:5")),
        new("Games", T("""
            press any key:5, game over:4, main menu:3, inventory:3, scoreboard:4, leaderboard:3, respawn:5, loadout:4, matchmaking:4,
            kills:3, assists:3, deaths:2, level up:4, quest:3, quests:3, victory:3, defeat:3, battle pass:5, find match:4, ammo:3,
            crafting:3, achievement unlocked:5, lobby:2, ranked:2, fps:1, xp:2, multiplayer:3, single player:3, equip:2, damage:1
            """)),
    ];

    public static readonly Category[] General =
    [
        new("Finance", T("payment:1, tax:1, vat:2, amount:1, total:1, gbp:1, usd:1, billing:2"),
            new("Invoices", T("invoice:5, invoice number:3, bill to:3, amount due:3, date due:2, subtotal:2")),
            new("Payslips", T("payslip:6, net pay:4, gross pay:4, national insurance:3, tax code:3, paye:3")),
            new("Receipts", T("receipt:5, order total:3, thank you for your purchase:4, paid with:2")),
            new("Bank Statements", T("bank statement:6, opening balance:4, closing balance:4, statement period:3"))),
        new("Career", T("employer:1, recruitment:2, vacancy:3, job description:4, internship:2"),
            new("CVs", T("""
                cv:4, curriculum vitae:6, resume:3, work experience:4, professional experience:4, employment:2,
                skills:2, technical skills:3, linkedin:3, references available:3, volunteering:2
                """)),
            new("Cover Letters", T("cover letter:6, dear hiring manager:6, i am writing to apply:6"))),
        new("Entertainment", T("tv series:3, episode:1, season:1, album:2"),
            new Category("Movies", T("movie:3, movies:3, film:3, films:3, watchlist:5, directed by:4, director:1"))),
        new("Manuals", T("""
            user manual:5, user guide:5, quick start guide:5, instruction manual:5, safety information:3, warranty:2,
            troubleshooting:2, package contents:4, motherboard:2, installation guide:4, manual:2
            """)),
        new("Gaming", T("gameplay:4, playstation:3, xbox:3, nintendo:3, steam:2, minecraft:4, multiplayer:3")),
        new("Travel", T("boarding pass:6, itinerary:4, flight:3, passenger:2, booking reference:4, check in:2, hotel:3")),
        new("Health", T("prescription:4, patient:3, nhs:3, diagnosis:3, vaccination:4, appointment:1")),
        new("Housing", T("tenancy agreement:6, tenant:3, landlord:3, tenancy:4, deposit scheme:3, letting agent:4")),
        new("Recipes", T("ingredients:4, tbsp:3, tsp:3, preheat:4, recipe:4")),
    ];
}
