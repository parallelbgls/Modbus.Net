// MARK-1 whole-line comment
[type ProbeFraming byteOrder='"LITTLE_ENDIAN"'
    [simple uint 8 a]                                          // MARK-2 trailing after code
    [const string 32 s "// not a comment inside string"]       // MARK-3 trailing after string
    [const string 32 t "/* not a comment inside string */"]
    [reserved uint 8 '0x00']                                   // MARK-4 trailing after single-quote value
    [virtual uint 32 totalFrameLength 'a + 1']                 // MARK-4b trailing after expression string
]
/* MARK-5 block comment first line
   MARK-5 block comment second line
*/
// MARK-6 don't scan this apostrophe as a string: it's prose
[validation "x // y" "desc /* z */"]
