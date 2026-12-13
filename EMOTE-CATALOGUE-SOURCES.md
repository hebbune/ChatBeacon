# Emote catalogue metadata sources

Standard Unicode shortcodes cross-matched against XIV Instant Messenger tree 93da4ef3197ef1b4272aa753a9fddfcefe7627bd and Twemoji v14.0.2 tree 7a3dad4a4da30497093dab22eafba135f02308e1. Artwork remains the existing Twemoji CDN under CC BY 4.0. Existing ChatBeacon shortcode definitions are retained. No Messenger artwork or implementation code is redistributed.

- https://github.com/iamcal/emoji-data (MIT, metadata blob 6e516059682eea9ea57f462d70ba37466d62fcbe)
- https://github.com/github/gemoji (MIT, metadata blob 65d4c8db9b110c241c7238ac0b0bbae6f8e6d0d7)
- https://github.com/NightmareXIV/XIVInstantMessenger (filenames only)
- https://github.com/twitter/twemoji (pinned v14.0.2 PNG asset paths)
- Common BTTV identifiers: https://github.com/sungorilla2036/RumbleChatEmotes/blob/master/emotes.json and public emoji pack metadata at https://nostr.com/naddr1qqr8gamfw33ksq3q07jk7htfv243u0x5ynn43scq9wrxtaasmrwwa8lfu2ydwag6cx2qxpqqqp65u3qvdns. Identifiers only; no artwork copied.
- BetterTTV CDN image variants: https://betterttv.com/developers/api

Local import reads only the two public name-to-ID maps from the locally installed Messenger configuration upon explicit request. Never share the original configuration; only the sanitized MessengerEmoteCatalog.json is intended for optional transfer.

## emoji-data license

The MIT License (MIT)

Copyright (c) 2013 Cal Henderson

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.


## gemoji license

Copyright (c) 2019 GitHub, Inc.

Permission is hereby granted, free of charge, to any person
obtaining a copy of this software and associated documentation
files (the "Software"), to deal in the Software without
restriction, including without limitation the rights to use,
copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the
Software is furnished to do so, subject to the following
conditions:

The above copyright notice and this permission notice shall be
included in all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND,
EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES
OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND
NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT
HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY,
WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING
FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR
OTHER DEALINGS IN THE SOFTWARE.

