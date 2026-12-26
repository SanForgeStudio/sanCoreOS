# SanScript, the sanCore language

Open **Code** from the menu, type a program, and press **Run** or F5. Programs
end in `.san`. Save them in the `apps` folder of a disk, and they show up in
**My apps**. In the terminal, `apps` lists them and `run (name)` starts one.

    print("Hello!")

## Values

    let age = 12              # a number
    let price = 2.5           # also a number
    let name = "Sam"          # a text. \n is a new line, \" is a quote
    let ready = true          # true or false
    let nothing = nil         # no value
    let list = [1, 2, 3]      # a list. The first item is list[0]
    let pet = {name: "Rex"}   # a map. Read it with pet.name or pet["name"]

Make a variable once with `let`. Change it without `let`:

    age = age + 1
    list[0] = 10
    pet.name = "Max"

`age += 1` is short for `age = age + 1`. `-=`, `*=` and `/=` work the same way.

A variable made inside a block (`if`, `while`, `for`, `func`) is gone after
its `end`. Everything after `#` or `//` is a comment.

## Calculating and comparing

    + - * /       calculate. + also joins texts: "I am " + 12
    %             what is left after dividing: 7 % 3 is 1
    == !=         the same, not the same
    < <= > >=     smaller and larger
    and or not    combine: if age > 8 and not ready

Only `false` and `nil` count as false.

## Choosing and repeating

    if age < 10
        print("young")
    else if age < 20
        print("older")
    else
        print("oldest")
    end

    while age < 20
        age = age + 1
    end

    for i = 1 to 10           # 1, 2, 3 and so on, 10 included
    end

    for i = 10 to 0 step -2   # 10, 8, 6, 4, 2, 0
    end

    for item in list          # also works on a map (its names) and a text
        print(item)
    end

`break` leaves a loop. `continue` goes on with the next round.

## Your own functions

    func add(a, b)
        return a + b
    end

    print(add(2, 3))

## Programs with a window

`window(title, width, height)` opens a window. After that, sanCore calls these
functions when your program has them:

    func update()             # about 30 times a second
    func click(x, y)          # the mouse was pressed at x, y
    func key(k)               # a key: "a", "left", "space", "enter", "escape"

The top left corner is 0, 0. This program moves a ball:

    let x = 0
    window("Ball", 400, 200)

    func update()
        x = (x + 4) % 400
        clear("black")
        circle(x, 100, 20, "red")
    end

A color is a name ("black", "white", "gray", "red", "green", "blue", "yellow",
"orange", "purple", "pink", "cyan", "brown"), or "#ff8800", or
`rgb(255, 136, 0)`.

    clear(color)                       fill the whole window
    rect(x, y, width, height, color)
    circle(x, y, radius, color)        x, y is the middle
    line(x1, y1, x2, y2, color)
    text(words, x, y, color, size)     color and size may be left out
    button(label, x, y, width, height) draws a button
    inside(x, y, left, top, width, height)
                                       is x, y in that area? For buttons
    width()  height()                  the size of the window
    mousex()  mousey()  mousedown()    the mouse now, -1 when it is outside

## Built-in functions

Talking to the user:

    print(a, b, ...)          shows values
    input(question)           waits for a line of text
    wait(milliseconds)        1000 is one second
    stop()                    ends the program

Numbers:

    num(text)                 a number from a text, or nil when it is not one
    round(x)  round(x, 2)     to a whole number, or to 2 decimals
    floor(x)  abs(x)  sqrt(x)  pow(x, y)  sin(x)  cos(x)
    min(a, b)  max(a, b)
    random(1, 6)              a whole number from 1 to 6

Texts:

    len(text)                 how many characters
    str(value)                any value as a text
    upper(text)  lower(text)  trim(text)
    sub(text, start, length)  a part. Without length: up to the end
    find(text, part)          where it starts, or -1
    replace(text, old, new)
    split(text, separator)    a list of texts
    join(list, separator)     the other way around

Lists and maps:

    len(list)
    push(list, item)          adds at the end
    pop(list)                 takes the last item off and gives it to you
    insert(list, place, item)
    remove(list, place)       takes an item out. For a map: remove(map, name)
    find(list, item)          its place, or -1
    sort(list)                a sorted copy
    keys(map)                 a list of its names
    has(map, name)            true or false

Time and files:

    time()                    milliseconds since the program started
    now()                     a map: year, month, day, hour, minute, second
    readfile(name)            the text of a file, or nil when there is none
    writefile(name, text)     saves a file
    type(value)               "number", "text", "list" and so on

A program can only use files in its own folder, and only save them where you
allowed saving in **Files**.

## When something goes wrong

The program stops, and sanCore shows the line and the reason. A program that
never ends cannot freeze sanCore: press **Stop**, close its window, or press
Ctrl+C in the terminal.

Your own names win from the built-in ones. After `let text = "hi"` you can no
longer draw with `text(...)`, so pick another name if you need both.
