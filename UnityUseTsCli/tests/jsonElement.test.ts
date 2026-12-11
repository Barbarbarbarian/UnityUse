/** jsonElement.ts mirrors System.Text.Json's JsonElement: the exact text of a value
 * (`GetRawText()`), number tokens as written, duplicate keys resolving to the last
 * one, and reads that throw when the value has another kind. The cases below are
 * what the C# engine's readers rely on. */

import assert from 'node:assert/strict'
import { test } from 'node:test'
import { JsonElement, JsonReadError, JsonSyntaxError } from '../src/jsonElement.ts'

const UNDEFINED = JsonElement.UNDEFINED

test('kinds, including "absent" for a property that is not there', () => {
  const root = JsonElement.parse('{"s":"x","n":1,"t":true,"f":false,"z":null,"o":{},"a":[]}')
  assert.equal(root.kind, 'object')
  assert.equal(root.get('s').kind, 'string')
  assert.equal(root.get('n').kind, 'number')
  assert.equal(root.get('t').kind, 'true')
  assert.equal(root.get('f').kind, 'false')
  assert.equal(root.get('z').kind, 'null')
  assert.equal(root.get('o').kind, 'object')
  assert.equal(root.get('a').kind, 'array')
  assert.equal(root.get('missing'), UNDEFINED)
  assert.equal(root.get('missing').kind, 'undefined')
  assert.equal(root.has('s'), true)
  assert.equal(root.has('missing'), false)
  assert.equal(root.has('z'), true)
})

test('GetRawText(): the value exactly as it stood in the document', () => {
  const root = JsonElement.parse('{"c" : [ 1.0E+2 , {"d":"\\u0041"} ] , "e" : [ 1, 2 ]}')
  assert.equal(root.get('c').raw, '[ 1.0E+2 , {"d":"\\u0041"} ]')
  assert.equal(root.get('c').at(0).raw, '1.0E+2')
  assert.equal(root.get('c').at(1).raw, '{"d":"\\u0041"}')
  assert.equal(root.get('c').at(1).get('d').raw, '"\\u0041"')
  assert.equal(root.get('c').at(1).get('d').getString(), 'A')
  assert.equal(root.get('e').raw, '[ 1, 2 ]')
  assert.equal(root.get('e').toString(), '[ 1, 2 ]')
})

test('ToString(): a string as its value, the literals as True / False, null and absent as nothing', () => {
  assert.equal(JsonElement.parse('"a\\nb\\"c"').toString(), 'a\nb"c')
  assert.equal(JsonElement.parse('1.0').toString(), '1.0')
  assert.equal(JsonElement.parse('true').toString(), 'True')
  assert.equal(JsonElement.parse('false').toString(), 'False')
  assert.equal(JsonElement.parse('null').toString(), '')
  assert.equal(UNDEFINED.toString(), '')
  assert.equal(JsonElement.parse('{ "a" : 1 }').toString(), '{ "a" : 1 }')
  assert.equal(JsonElement.parse('[ 1 ]').toString(), '[ 1 ]')
})

test('GetString() unchecked: a JSON null reads as null (readString), any other kind throws', () => {
  assert.equal(JsonElement.parse('null').readString(), null)
  assert.equal(JsonElement.parse('"x"').readString(), 'x')
  assert.throws(() => JsonElement.parse('5').readString(), JsonReadError)
  assert.throws(() => UNDEFINED.readString(), /Operation is not valid due to the current state of the object\./)
})

test("the text of a refused read is the C# exception's", () => {
  const items = JsonElement.parse('[1, "s", [1], true, null]').items()
  assert.throws(() => items[0]!.getString(), /The requested operation requires an element of type 'String', but the target element has type 'Number'\./)
  assert.throws(() => items[0]!.get('x'), /The requested operation requires an element of type 'Object', but the target element has type 'Number'\./)
  assert.throws(() => items[0]!.items(), /The requested operation requires an element of type 'Array', but the target element has type 'Number'\./)
  assert.throws(() => items[1]!.getInt32(), /The requested operation requires an element of type 'Number', but the target element has type 'String'\./)
  assert.throws(() => items[1]!.getBoolean(), /The requested operation requires an element of type 'Boolean', but the target element has type 'String'\./)
  assert.throws(() => items[2]!.getDouble(), /The requested operation requires an element of type 'Number', but the target element has type 'Array'\./)
  assert.throws(() => items[3]!.get('x'), /The requested operation requires an element of type 'Object', but the target element has type 'True'\./)
  assert.throws(() => items[4]!.getInt32(), /The requested operation requires an element of type 'Number', but the target element has type 'Null'\./)
  assert.throws(() => items[4]!.getBoolean(), /The requested operation requires an element of type 'Boolean', but the target element has type 'Null'\./)
  assert.throws(() => UNDEFINED.get('x'), /Operation is not valid due to the current state of the object\./)
  assert.throws(() => UNDEFINED.getString(), /Operation is not valid due to the current state of the object\./)
  assert.throws(() => UNDEFINED.items(), /Operation is not valid due to the current state of the object\./)
  assert.throws(() => UNDEFINED.getBoolean(), /The requested operation requires an element of type 'Boolean', but the target element has type 'Undefined'\./)
  // A number that is not an integer: FormatException's text
  for (const text of ['1.5', '1e3', '1.0', '2147483648', '2147483649', '-2147483649']) {
    assert.throws(() => JsonElement.parse(text).getInt32(), /One of the identified items was in an invalid format\./, text)
  }
})

test('a number token is kept as written — no double in between', () => {
  const root = JsonElement.parse('{"a":1.0,"b":1E+05,"c":12345678901234567890,"d":-0,"e":18446744073709551615,"f":1.50,"g":-1.5e-7,"h":0.10}')
  assert.equal(root.get('a').raw, '1.0')
  assert.equal(root.get('b').raw, '1E+05')
  assert.equal(root.get('c').raw, '12345678901234567890')
  assert.equal(root.get('d').raw, '-0')
  assert.equal(root.get('e').raw, '18446744073709551615')
  assert.equal(root.get('f').raw, '1.50')
  assert.equal(root.get('g').raw, '-1.5e-7')
  assert.equal(root.get('h').raw, '0.10')
  assert.equal(root.get('a').getDouble(), 1)
  assert.equal(root.get('b').getDouble(), 100000)
  assert.equal(root.get('c').getDouble(), 12345678901234567000)
  assert.equal(Object.is(root.get('d').getDouble(), -0), true)
})

test('GetProperty resolves duplicate keys to the LAST one; EnumerateObject lists them all', () => {
  const root = JsonElement.parse('{"a":1,"a":2,"b":{"c":[1.0E+2,{"d":"A"}]}}')
  assert.equal(root.get('a').getInt32(), 2)
  assert.deepEqual(
    root.properties().map(([name, value]) => [name, value.raw]),
    [['a', '1'], ['a', '2'], ['b', '{"c":[1.0E+2,{"d":"A"}]}']],
  )
  const later = JsonElement.parse('{"a":1,"b":0,"a":{"x":9}}')
  assert.equal(later.get('a').kind, 'object')
  assert.equal(later.get('a').get('x').getInt32(), 9)
  const empty = JsonElement.parse('{"a":1,"b":0,"a":null}')
  assert.equal(empty.get('a').kind, 'null')
  assert.equal(empty.has('a'), true)
})

test('GetDouble / GetSingle / GetInt32 / GetInt64', () => {
  const root = JsonElement.parse('[1.25, 123456.78, 2147483647, -2147483648, 9223372036854775807, -9223372036854775808, 0]')
  const items = root.items()
  assert.equal(items[0]!.getDouble(), 1.25)
  assert.equal(items[0]!.getSingle(), Math.fround(1.25))
  assert.equal(items[1]!.getSingle(), Math.fround(123456.78))
  assert.equal(items[2]!.getInt32(), 2147483647)
  assert.equal(items[3]!.getInt32(), -2147483648)
  assert.equal(items[4]!.getInt64(), 9223372036854775807n)
  assert.equal(items[5]!.getInt64(), -9223372036854775808n)
  assert.equal(items[6]!.getInt64(), 0n)
  assert.equal(root.length, 7)
})

test('GetInt32 rejects a fraction, an exponent and anything outside int32', () => {
  for (const text of ['1.5', '1e3', '1E+03', '2147483648', '-2147483649', '"1"', '1.0']) {
    const element = JsonElement.parse(text)
    assert.throws(() => element.getInt32(), JsonReadError, text)
  }
  assert.equal(JsonElement.parse('1.0').getDouble(), 1)
  assert.equal(JsonElement.parse('1e3').getDouble(), 1000)
})

test('GetInt64 rejects a fraction and anything outside int64', () => {
  assert.throws(() => JsonElement.parse('12345678901234567890').getInt64(), JsonReadError)
  assert.throws(() => JsonElement.parse('1.5').getInt64(), JsonReadError)
  assert.throws(() => JsonElement.parse('-9223372036854775809').getInt64(), JsonReadError)
})

test('a read that does not fit the kind throws', () => {
  const root = JsonElement.parse('{"s":"a","n":1,"b":true,"z":null}')
  assert.throws(() => root.get('n').getString(), JsonReadError)
  assert.throws(() => root.get('s').getBoolean(), JsonReadError)
  assert.throws(() => root.get('n').getBoolean(), JsonReadError)
  assert.throws(() => root.get('b').getDouble(), JsonReadError)
  assert.throws(() => root.get('z').getDouble(), JsonReadError)
  assert.throws(() => root.get('s').getInt32(), JsonReadError)
  assert.throws(() => root.get('missing').getString(), JsonReadError)
  assert.throws(() => root.get('s').get('x'), JsonReadError)
  assert.throws(() => root.get('s').properties(), JsonReadError)
  assert.throws(() => root.get('s').items(), JsonReadError)
  assert.throws(() => root.get('z').items(), JsonReadError)
  assert.throws(() => JsonElement.parse('[1]').at(1), JsonReadError)
})

test('the string value is decoded, escapes and all', () => {
  const root = JsonElement.parse('{"a":"中 \\"q\\" \\\\ \\n \\t \\u0041 \\ud83d\\ude00 \\/"}')
  assert.equal(root.get('a').getString(), '中 "q" \\ \n \t A 😀 /')
})

test('not JSON: strict, the way JsonDocument is', () => {
  for (const text of [
    '',
    'x',
    '{',
    '{"a":1,}',
    '{"a" 1}',
    '{"a":1} {"b":2}',
    '[1 2]',
    '[,]',
    "{'a':1}",
    '{a:1}',
    '{"a":01}',
    '{"a":+1}',
    '{"a":.5}',
    '{"a":1.}',
    '{"a":1e}',
    '{"a":"\\x41"}',
    '{"a":"unterminated}',
    '{"a":"raw\ttab"}',
    '{/* comment */"a":1}',
    'True',
    'undefined',
    'NaN',
    '\uFEFF{}',
    '{"a":1}// c',
  ]) {
    assert.throws(() => JsonElement.parse(text), JsonSyntaxError, text)
  }
  assert.equal(JsonElement.parse(' {"a":[1,2]} ').get('a').at(1).getInt32(), 2)
})

test('every JSON value can be the document', () => {
  assert.equal(JsonElement.parse('null').kind, 'null')
  assert.equal(JsonElement.parse('true').kind, 'true')
  assert.equal(JsonElement.parse('-1.5e3').raw, '-1.5e3')
  assert.equal(JsonElement.parse('"x"').getString(), 'x')
  assert.equal(JsonElement.parse('[]').length, 0)
  assert.equal(JsonElement.parse('{}').properties().length, 0)
  assert.throws(() => JsonElement.parse('null').get('a'), JsonReadError)
  assert.throws(() => JsonElement.parse('1').items(), JsonReadError)
})

test('nesting is limited to 64 levels, as in JsonDocument', () => {
  const depth = (levels: number): string => `${'['.repeat(levels)}${']'.repeat(levels)}`
  assert.equal(JsonElement.parse(depth(64)).kind, 'array')
  assert.throws(() => JsonElement.parse(depth(65)), JsonSyntaxError)
  const objects = (levels: number): string => `${'{"a":'.repeat(levels)}1${'}'.repeat(levels)}`
  assert.equal(JsonElement.parse(objects(64)).kind, 'object')
  assert.throws(() => JsonElement.parse(objects(65)), JsonSyntaxError)
})

test('whitespace around and between tokens is fine, an empty key is a key', () => {
  assert.equal(JsonElement.parse('  {"a" : [ 1 , 2 ] } \r\n\t').get('a').length, 2)
  assert.equal(JsonElement.parse('{"":1}').get('').getInt32(), 1)
  assert.equal(JsonElement.parse('"\\u0000"').getString(), '\u0000')
})

test('a lone surrogate escape is accepted by the reader, but not as a string value', () => {
  const root = JsonElement.parse('{"a":"\\ud800","b":"\\udc00","c":"\\ud83d\\ude00","d":"x\\udfffy"}')
  assert.throws(() => root.get('a').getString(), JsonReadError)
  assert.throws(() => root.get('b').getString(), JsonReadError)
  assert.throws(() => root.get('d').getString(), JsonReadError)
  assert.equal(root.get('c').getString(), '😀')
})
