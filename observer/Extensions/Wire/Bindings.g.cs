namespace IMHelper.Extensions.V1
{
    public sealed class Challenge
    {
        [Rule(Min = 1)] public string @instance;
        [Rule(Min = 1)] public string @nonce;
        public Binding @binding;
        [Rule(Min = 1)] public string @plugin;
        [Rule(Min = 1)] public string @version;
        [Rule(Min = 64)] public string @digest;
    }
    public sealed class SourceFrame
    {
        [Rule(Min = 1)] public string @application;
        [Rule(Min = 64)] public string @image;
        [Rule(Min = 1)] public string @handle;
        [Rule(Min = 1)] public int @pid;
        [Rule(Min = 1)] public string @start;
        public Chat @chat;
        public string[] @positions;
    }
    public sealed class Attestation
    {
        public SourceFrame @frame;
        [Rule(Min = 1)] public string @signature;
    }
    public sealed class Empty
    {
    }
    public sealed class Fault
    {
        [Rule(Values = "-32001|-32002|-32003|-32004|-32005|-32006|-32007|-32008|-32601|-32602")] public int @code;
        public string @message;
    }
    public sealed class Hello
    {
        [Rule(Values = "1")] public int @protocol;
        [Rule(Min = 1)] public string @instance;
        public string[] @grants;
    }
    public sealed class Ready
    {
        [Rule(Values = "1")] public int @protocol;
        public string[] @capabilities;
        public string @targetVersion;
        public string @reason;
    }
    public sealed class Binding
    {
        [Rule(Min = 1)] public string @window;
        [Rule(Min = 1)] public int @generation;
    }
    public sealed class WindowInfo
    {
        public Binding @binding;
        public int @x;
        public int @y;
        [Rule(Min = 0)] public int @width;
        [Rule(Min = 0)] public int @height;
        public bool @visible;
    }
    public sealed class WindowList
    {
        public WindowInfo[] @items;
    }
    public sealed class Stamp
    {
        [Rule(Min = 1)] public string @instance;
        [Rule(Min = 1)] public int @sequence;
        [Rule(Time = true)] public string @observed;
    }
    public sealed class WindowEvent
    {
        public Stamp @stamp;
        [Rule(Values = "open|move|switch|hide|close")] public string @change;
        public WindowInfo @info;
    }
    public sealed class ChatEvent
    {
        public Stamp @stamp;
        public Binding @binding;
    }
    public sealed class InboxEvent
    {
        public Stamp @stamp;
        [Rule(Min = 1)] public string @account;
    }
    public sealed class GroupContext
    {
        public string @member;
        [Rule(Values = "self|other|all|none|unknown")] public string @mention;
        public bool @quoted;
        public bool @forwarded;
        public string @original;
    }
    public sealed class Message
    {
        [Rule(Min = 1)] public string @anchor;
        [Rule(Values = "self|other|system|unknown")] public string @direction;
        public string @text;
        [Rule(Optional = true)] public GroupContext @context;
    }
    public sealed class Chat
    {
        public Binding @binding;
        public string @account;
        public string @conversation;
        public string @title;
        [Rule(Min = 1)] public string @evidence;
        public bool @group;
        public Message[] @messages;
        public string @tail;
        public bool @bottom;
        [Rule(Values = "empty|draft|composing|unknown")] public string @input;
        public bool @button;
        [Rule(Values = "initial|live|history|recovery")] public string @phase;
    }
    public sealed class Scan
    {
        public string @account;
        public string @folder;
        public string @cursor;
    }
    public sealed class ThreadInfo
    {
        [Rule(Min = 1)] public string @conversation;
        public bool @unread;
        [Rule(Min = 0)] public int? @count;
        public bool @muted;
        public string @batch;
    }
    public sealed class Inbox
    {
        public ThreadInfo[] @items;
        public string @next;
        public string @gap;
    }
    public sealed class Open
    {
        [Rule(Min = 1)] public string @account;
        [Rule(Min = 1)] public string @conversation;
        [Rule(Min = 1)] public string @batch;
        [Rule(Min = 1)] public string @approval;
        [Rule(Time = true)] public string @expires;
    }
    public sealed class Opened
    {
        [Rule(Optional = true)] public Binding @binding;
        public string @reason;
    }
    public sealed class Page
    {
        public Binding @binding;
        public string @cursor;
        [Rule(Min = 1)] public int @limit;
    }
    public sealed class History
    {
        public Message[] @messages;
        public string @next;
        public bool @boundary;
        public string @reason;
    }
    public sealed class TargetCheck
    {
        public Binding @binding;
        [Rule(Min = 1)] public string @account;
        [Rule(Min = 1)] public string @conversation;
        [Rule(Min = 1)] public string @tail;
        [Rule(Min = 1)] public string @operation;
        [Rule(Optional = true)] public GroupContext @context;
    }
    public sealed class Permit
    {
        [Rule(Min = 1)] public string @ticket;
        [Rule(Time = true)] public string @expires;
    }
    public sealed class Commit
    {
        public TargetCheck @target;
        public Permit @permit;
        [Rule(Min = 1)] public string @body;
        [Rule(Min = 1)] public string @digest;
        [Rule(Time = true)] public string @expires;
    }
    public sealed class Cancel
    {
        [Rule(Min = 1)] public string @operation;
    }
    public sealed class Outcome
    {
        [Rule(Values = "notExecuted|pendingEcho|unknown")] public string @status;
    }
    public sealed class FeedQuery
    {
        [Rule(Min = 1)] public string @account;
        public string @anchor;
        [Rule(Min = 1)] public int @pages;
        [Rule(Min = 1)] public int @milliseconds;
    }
    public sealed class Post
    {
        public string @author;
        [Rule(Min = 1)] public string @anchor;
        public string @text;
    }
    public sealed class Feed
    {
        public Post[] @items;
        public string @overlap;
        public bool @complete;
        public string @reason;
    }
    internal static class Methods
    {
        internal static System.Type Payload(string method, bool response, bool notification)
        {
            switch (method)
            {
                case "initialize": return notification ? null : response ? typeof(Ready) : typeof(Hello);
                case "shutdown": return notification ? null : response ? typeof(Empty) : typeof(Empty);
                case "windows.list": return notification ? null : response ? typeof(WindowList) : typeof(Empty);
                case "chat.snapshot": return notification ? null : response ? typeof(Chat) : typeof(Binding);
                case "chat.attest": return notification ? null : response ? typeof(Attestation) : typeof(Challenge);
                case "inbox.scan": return notification ? null : response ? typeof(Inbox) : typeof(Scan);
                case "inbox.open": return notification ? null : response ? typeof(Opened) : typeof(Open);
                case "history.page": return notification ? null : response ? typeof(History) : typeof(Page);
                case "feed.scan": return notification ? null : response ? typeof(Feed) : typeof(FeedQuery);
                case "send.prepare": return notification ? null : response ? typeof(Permit) : typeof(TargetCheck);
                case "send.commit": return notification ? null : response ? typeof(Outcome) : typeof(Commit);
                case "send.cancel": return notification ? null : response ? typeof(Outcome) : typeof(Cancel);
                case "window.changed": return notification ? typeof(WindowEvent) : null;
                case "chat.changed": return notification ? typeof(ChatEvent) : null;
                case "inbox.changed": return notification ? typeof(InboxEvent) : null;
                default: return null;
            }
        }
    }
}
