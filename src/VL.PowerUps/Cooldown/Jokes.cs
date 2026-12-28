namespace VL.PowerUps.Cooldown;

/// <summary>Dad jokes for people who patch, all about vvvv beta and gamma. The answer comes after a moment.</summary>
static class Jokes
{
    static readonly (string Question, string Answer)[] s_all =
    [
        // Both
        ("Four Vs walk into a bar", "\"Two double-u, please\""),
        ("How do you pronounce vvvv?", "v. The 4 is the spread count"),
        ("Why don't vvvv users ever press Run?", "It has been running the whole time. You should stop for a bit"),
        ("When is a patch finished?", "When the doors open"),
        ("How do you tidy up a spaghetti patch?", "Put it in a subpatch. Now it's ravioli"),
        ("Why is geometry so easy in vvvv?", "A full circle is 1. Everyone else needs 360"),
        ("Where do new Quads meet?", "At 0, 0. All of them. That's why it flickers"),
        ("What did the IOBox say to the pin?", "You're just my type"),
        ("Why is the Damper always late?", "The closer it gets, the slower it goes"),
        ("How is the LFO feeling today?", "Better and better. Then it starts over"),
        ("Why did the FrameDelay laugh?", "It just got the joke from the last frame"),
        ("Why shouldn't you argue with an S+H?", "It samples one moment and holds it against you"),
        ("What is a TogEdge interested in?", "Only the ups and downs"),
        ("Why are parties at the MonoFlop's so short?", "One bang, one second, and everyone goes home"),
        ("How do you catch a bang?", "Be quick. It only stays for one frame"),
        ("Why does the RandomSpread always bring the same present?", "Nobody changed its seed"),
        ("What's the fastest way to finish a patch?", "F1, copy the help patch, look busy"),
        ("How many vvvv users does it take to change a light bulb?", "One. But now it's on DMX and reacts to music"),
        ("How does a vvvv user leave fullscreen?", "Alt+Enter. Alt+F4. The power plug"),

        // The grey Quad
        ("What is vvvv's favorite color?", "Grey. On grey. With a grey Quad"),
        ("Why is the grey Quad so modest?", "It's almost a logo, but deep down it's just two triangles"),
        ("How do you design a logo for vvvv?", "Create a Quad. Leave it grey. Send the invoice"),

        // Mac, Linux and the rainbow
        ("When will vvvv be on Mac?!", "Somewhere over the rainbow"),
        ("When will vvvv be on Linux?!", "Get in line. The Mac users were here first"),
        ("How do you run vvvv on a Mac?", "With Parallels. In a parallel world it runs natively"),
        ("How do you spot a new user on the forum?", "\"Hi all, love vvvv! When will it be on Mac?\""),
        ("Which song do you pick for an all-grey editor?", "Somewhere over the rainbow"),
        ("What do you find at the end of the rainbow?", "Hue 1. Which is hue 0 again"),

        // TextureFX
        ("What are a TextureFX user's famous last words?", "Just one more Glow"),
        ("Why did the texture take so many selfies?", "It had a TextureFX for every mood"),
        ("How do you save a boring image?", "Ten TextureFX. And the next morning? Remove nine"),

        // Legends of beta
        ("Where did beta users learn to patch?", "From girlpower. Then they started a boygroup"),
        ("Why were girlpower's spreads never boring?", "It knew how to spice them up"),
        ("Why can't a boygroup perform without its server?", "Nobody else knows the lyrics"),
        ("What do you call a boygroup with one client?", "A solo artist on localhost"),
        ("How do you call Herr Inspektor to a crime scene?", "Ctrl+I. Or Ctrl+Shift+I if you need backup"),
        ("Herr Inspektor, what do we know about the victim?", "A node. All red. Last seen in a folder that no longer exists"),
        ("Why does Herr Inspektor solve every case?", "He knows where the pins are hidden"),
        ("How did beta users get dark mode?", "They knew Kalle"),
        ("Why is the whole patch suddenly pink?", "Somebody introduced it to Kalle"),
        ("Which node passes every background check?", "Kalle"),
        ("Why is Stallone the toughest node in beta?", "It takes slices from all sides and is still standing"),
        ("How many inputs does Stallone need?", "One for every sequel"),
        ("What happens when a spread meets Stallone?", "It gets split up. Round by round, slice by slice"),

        // beta
        ("How do you know a beta patch is the final version?", "You don't. The file always says v4"),
        ("Why does a beta spread never end?", "After the last slice comes slice 0"),
        ("What do you get when you connect a joke to nil?", "Ø"),
        ("Why does nobody invite nil to the party?", "As soon as it comes in, nothing gets drawn"),
        ("What does a boygroup do on tour?", "The server sings, the clients move their lips"),
        ("What happens to a node after Ctrl+B?", "It turns blue, joins a boygroup and gets its own fans"),
        ("Why was the boygroup out of sync?", "One client was planning a solo career"),
        ("What is beta's boygroup demo called?", "takethat.v4p. That's not a joke, look it up"),
        ("Which program did beta ship, fully official?", "crack.exe. No further questions"),
        ("How do you set up beta, completely legally?", "You run crack.exe"),
        ("How do you tell beta politely that the exhibition has opened?", "/shutup"),
        ("Does beta still listen to anyone after /shutup?", "Only to Alt+F4"),
        ("What made crack.exe look even more trustworthy?", "The ASCII animation and the rainbow MIDI file"),
        ("What does DeNiro say to a jittery value?", "You talkin' to me?"),
        ("Which two beta nodes belong in an action movie?", "Stallone does the slicing, DeNiro keeps it smooth"),
        ("What was beta's idea of a warm welcome?", "\"Everything you know is wrong\""),
        ("What did beta call a patch you hadn't named yet?", "callmenames.v4p. It was asking for it"),
        ("Who was the biggest critic of crack.exe?", "The virus scanner. It never got the joke"),
        ("How do you explain crack.exe to the IT department?", "Slowly. And with the sound off"),
        ("How do you make crack.exe safe for customers?", "Rename it to setup.exe. Same file, better reputation"),
        ("Why was beta so stressed?", "The whole show was hanging by a single thread"),
        ("Why does nobody tell the TTY Renderer a secret?", "It writes everything down"),
        ("Why did the beta node turn red?", "Somebody moved its folder. Now it can't find home"),

        // From beta to gamma
        ("How far is it from beta to gamma?", "One letter. Or more than seven years"),
        ("What comes after gamma?", "Delta. Ask again in seven years"),
        ("A beta user walks into a gamma bar", "And middle-clicks everything, looking for the menu"),
        ("What did InputMorph do after moving to gamma?", "Changed its name to Lerp and settled down with two inputs"),
        ("Why did Cons and Concat split up in gamma?", "One wanted to stay single. Concat got the spreads"),
        ("Why do quaternions argue since they moved to gamma?", "Now the other one goes first"),

        // gamma
        ("Why does a gamma link wear a yellow sock?", "It's seeing two nodes at once and getting cold feet"),
        ("What did one pad say to the other?", "Same name, same value. We must be related"),
        ("Why does Update envy Create?", "Create works once. Update has to work every frame"),
        ("Why do process nodes never forget your birthday?", "They have state. Operations forget you right away"),
        ("How did the Cache region react to the big news?", "Not at all. Its inputs hadn't changed"),
        ("Why did the If region stay in bed?", "Its condition wasn't good enough"),
        ("Why is the ForEach region so tired?", "It treats every slice like the only one"),
        ("What do you call someone who always has the last word?", "HoldLatest"),
        ("What does a hungry patch order?", "Nugets. With all the dependencies"),
        ("How does a Fuse user find the light switch?", "By its signed distance. Negative means you're in the wall"),
        ("Why did the exported app feel homesick?", "It left all its assets on the other computer"),
    ];

    static readonly int[] s_order = Enumerable.Range(0, s_all.Length).OrderBy(_ => Random.Shared.Next()).ToArray();
    static int s_next;

    /// <summary>Each one comes once before the first one comes again.</summary>
    public static (string Question, string Answer) Next() => s_all[s_order[s_next++ % s_order.Length]];
}
