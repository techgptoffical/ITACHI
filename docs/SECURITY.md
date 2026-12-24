# Security

## What can happen without asking you

| Kind of action | Examples | When you ask directly | When a model or ITACHI itself wants it |
|---|---|---|---|
| Read | your tasks, a public page | runs | runs |
| Can be undone | add a task, open an app, pause a video, make an edited copy | asks first in Observer; runs in Balanced and Autonomous | asks first in Observer; runs in Balanced and Autonomous |
| Has consequences | click or type in an app, close a window or tab, change a calendar | asks first in Observer; runs in Balanced and Autonomous | asks first in Observer and Balanced, unless you gave standing permission for that app or site; in Autonomous, clicking, typing and closing also run when your own words asked for exactly that, and standing permission covers the rest |
| Cannot be undone | send mail, publish, spend, delete | asks every time | asks every time |

Observer only suggests: it asks before anything that changes something, even when you ask directly, and you may approve that one action. Standing permission never covers an irreversible action, a shutdown/restart/sleep, or a consequential action that follows from outside content ITACHI read.

You can set each one to Always or Never in Settings, Permissions. Changing settings and granting permissions can only be done by you.

Not built at all, on purpose: sending email, accepting a sponsorship, publishing a video, spending money, deleting your files, running shell commands. There is no code path that does them.

## Text from outside is never an instruction

Mail, web pages, window contents, calendar entries and imported chats are marked as untrusted as soon as a model has read them. From then on in that request:

- anything with consequences needs your approval, whatever your standing permissions say. The one exception, in Autonomous only, is an ordinary press in the window in front that your own words asked for; buying, sending, deleting and the like still ask. See "Pressing without asking";
- pages can only be opened if you or a source gave the address exactly, so private text can't be smuggled out inside a made-up link;
- facts are saved as "assumed", not confirmed.

Private tools — your plan and tasks, memory, mail, earlier chats, the screen, your files and connected accounts — are not offered to an online model at all, unless you turn on "Let the online AI see private things" or the server is on this PC. Amounts, dates and brand names that are not literally in the message are discarded.

## Pressing without asking

In Autonomous, pressing, typing, and closing a window or tab go ahead without a question only when code, not the model, finds all of this true. In Balanced the same request asks first, unless you gave standing permission for that app or site; in Observer it always asks.

1. Your own words from about the last 45 seconds ask for something to be opened, played, pressed or closed, and don't say "don't".
2. What was found is ordinary. Labels that buy, pay, send, post, publish, upload, delete, install or transfer always wait for a yes. Lesser ones, such as allow, accept or sign out, go ahead only if you named them.
3. No web page or mail was read for this request.
4. Fewer than fifteen presses so far in this request.

What remains open: a page could give a harmful link a harmless name.

## Stopping it

- `Ctrl+Alt+End` stops everything at once and stays stopped until you say or type "resume". It works even if the model is stuck.
- `Ctrl+Alt+X` dismisses what is on screen and stops speech.
- Say "stop" at any time.

## Credentials

API keys and account tokens are encrypted with Windows data protection for your user account, in `data\secrets`. Each is sent only to the service it belongs to, over an encrypted connection. They are never written to logs, settings, the database or source files. ITACHI never asks for your Google password: sign-in happens on Google's own page in your browser.

## Microphone and screen

- The microphone is closed unless you press `Ctrl+Alt+V` or turn on the wake word, which is off by default. With it on, sound is checked for the name on this PC. Only when the name is heard does sound go to Google, starting about 1.6 seconds before it. The wake word is set to be easily woken, so other talk or a TV can sometimes open a conversation. A mark on ITACHI's line shows whenever it is open.
- Window titles are used in memory to notice what you're doing and are not stored.
- No screenshots are uploaded. Text recognition runs in Windows.
- While a recorder is running, the overlay hides itself and the local model leaves the graphics card.

## What leaves the PC

| When | What | To |
|---|---|---|
| You ask about a person, place or topic | the topic | Wikipedia, Wikidata, Wikimedia Commons; Openverse too for a visual explanation |
| You ask for research or ideas | search words | Google News, arXiv, GitHub, Hacker News, the pages found |
| You add a Gemini key | your voice while a conversation is open | Google. On the free plan Google may use it to improve its products. |
| You turn on "Use an online AI" | your questions, and what ITACHI looks up to answer them; not mail, memory or earlier chats | the service you chose |
| You also turn on "Let the online AI see private things" | mail, memory and earlier chats, when a question needs them | the same service |
| You press Download under Offline | nothing about you, only the request for the file | GitHub or Hugging Face |
| You connect an account | requests to that account | Google or GitHub |
| You set up the phone | encrypted text | your own Cloudflare account |

Money: ITACHI itself costs nothing and buys nothing. Paid AI services (OpenAI, Anthropic, paid OpenRouter models, and a custom address that isn't on this PC) stay off while the monthly budget in Settings, AI is 0, which is the default. If you set a budget above 0, each paid request is checked against it using your estimated cost per paid request, and that estimate is recorded in Usage; it is an estimate you set, not the service's actual billing, which ITACHI can't see. Gemini and Groq are treated as free-tier — use a key without billing if you want them to stay free — OpenRouter models ending in “:free” and a custom server on this PC are free. ITACHI also limits online requests in a day (200 unless you change it).

## Games and protected apps

ITACHI does nothing to a game: it does not read, hook, inject or type into it. It only notices that a game is in front and goes quiet. It does not touch the Windows sign-in screen or administrator prompts, refuses to press approval shortcuts, and refuses to press its own buttons.

## Checked by tests

`ServiceTests`, `CoreTests`, `ConnectorTests`, `PhoneTests`, `ChatTests`: a hijacked model asking for money, deletion, grants and approvals; a malicious email; altered history; an approval reused for a different action; an approval after a restart; forged and moved phone messages; another program calling the pipe; crafted archives.

## Known limits

- ITACHI runs with your user rights. Other software running as you could read its database.
- The phone's key is in the pairing code and in the phone browser's storage. Anyone with the unlocked phone can see the summary. Pairing again locks out the old phone.
- No independent security review has been done.
