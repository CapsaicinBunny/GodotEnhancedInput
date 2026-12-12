/** @format */

// Converts a C# declaration from an API page into its GDScript form, member for member: the
// GDScript API mirrors the C# one under GDScript's naming conventions (classes and enums keep
// their names; methods, properties, parameters and signals are snake_case, as Godot's
// String.to_snake_case() writes them; constants and enum values are CONSTANT_CASE) and Godot's
// types (float for float and double, Array[T] for lists, Callable for delegates, Variant for
// generic type parameters). It has no DOM dependencies, so it can be checked outside a browser.
//
//   gdscriptDeclaration( "public bool WasCanceled(EnhancedInputAction action)" )
//   → { kind: "method", text: "func was_canceled(action: EnhancedInputAction) -> bool" }
//
// Events need their delegate's parameters: the result's kind is "event" with the delegate type in
// `delegate`, and signalDeclaration() completes it once the caller has the delegate's declaration.

const modifiers = new Set( [
  "public", "protected", "internal", "private", "sealed", "abstract", "virtual", "override", "readonly", "new",
  "partial", "unsafe", "extern", "required", "async", "volatile", "const", "static", "event", "implicit", "explicit",
  "file", "ref", "scoped",
] );

const primitives = new Map( Object.entries( {
  bool: "bool", Boolean: "bool",
  byte: "int", sbyte: "int", short: "int", ushort: "int", int: "int", uint: "int", long: "int", ulong: "int",
  nint: "int", nuint: "int", Byte: "int", SByte: "int", Int16: "int", UInt16: "int", Int32: "int", UInt32: "int",
  Int64: "int", UInt64: "int",
  float: "float", double: "float", decimal: "float", Single: "float", Double: "float", Decimal: "float",
  string: "String", char: "String", String: "String", Char: "String",
  object: "Variant", dynamic: "Variant", Object: "Variant", Variant: "Variant",
  void: "void", Void: "void",
} ) );
const lists = new Set( [
  "IEnumerable", "IReadOnlyList", "IList", "List", "ICollection", "IReadOnlyCollection", "Array", "ReadOnlySpan", "Span",
  "HashSet", "ISet", "IReadOnlySet", "ReadOnlyMemory", "Memory", "ImmutableArray", "ImmutableList", "Queue", "Stack",
  "ReadOnlyCollection", "SortedSet", "LinkedList",
] );
const dictionaries = new Set( [
  "Dictionary", "IReadOnlyDictionary", "IDictionary", "ReadOnlyDictionary", "SortedDictionary", "ConcurrentDictionary",
  "ImmutableDictionary", "FrozenDictionary",
] );
const callables = new Set( [ "Action", "Func", "Predicate", "Comparison", "EventHandler", "Callable", "Delegate" ] );
const namespaces = new Set( [
  "global::System", "System", "Godot", "GodotEnhancedInput", "Collections", "Generic", "Linq", "Threading", "Tasks",
  "ObjectModel", "Immutable", "Frozen", "Concurrent",
] );

// GDScript's keywords (gdscript_basics.html#keywords) and word operators: a name that is one gets a
// trailing underscore ("class" → "class_").
const keywords = new Set( [
  "if", "elif", "else", "for", "while", "match", "when", "break", "continue", "pass", "return", "class", "class_name",
  "extends", "is", "in", "as", "self", "super", "signal", "func", "static", "const", "enum", "var", "breakpoint",
  "preload", "await", "yield", "assert", "void", "PI", "TAU", "INF", "NAN", "not", "and", "or", "true", "false", "null",
] );

function safe ( name )
{
  return keywords.has( name ) ? `${ name }_` : name;
}

// Built-in types that are values in GDScript: they cannot be null, so a C# null default becomes the
// type's empty value, and a C# nullable value type (int?) becomes Variant.
const valueTypes = /^(bool|int|float|String|StringName|NodePath|Vector[234]i?|Rect2i?|Transform[23]D|Plane|Quaternion|AABB|Basis|Projection|Color|RID|Callable|Signal|Array(\[.*\])?|Dictionary(\[.*\])?|Packed\w+Array)$/;

function emptyValue ( type )
{
  const empty = { bool: "false", int: "0", float: "0.0", String: "\"\"", StringName: "&\"\"", NodePath: "^\"\"" }[ type ];
  if ( empty ) return empty;
  if ( type.startsWith( "Array" ) ) return "[]";
  if ( type.startsWith( "Dictionary" ) ) return "{}";
  return valueTypes.test( type ) ? `${ type }()` : null;
}

// Godot's String.to_snake_case(): "WasCanceled" → "was_canceled", "Axis1D" → "axis_1d", "GetXRPose" → "get_xr_pose".
export function snakeCase ( name )
{
  let out = "";
  for ( let i = 0; i < name.length; i++ )
  {
    const c = name[ i ], prev = name[ i - 1 ], next = name[ i + 1 ];
    if ( i > 0 )
    {
      const prevUpper = isUpper( prev ), prevLower = isLower( prev ), prevDigit = isDigit( prev );
      const currUpper = isUpper( c ), currLower = isLower( c ), currDigit = isDigit( c );
      const nextLower = next !== undefined && isLower( next );
      if ( ( prevLower && currUpper ) || ( ( prevUpper || prevDigit ) && currUpper && nextLower ) ||
        ( prevDigit && currLower && nextLower ) || ( ( prevUpper || prevLower ) && currDigit ) ) out += "_";
    }
    out += c.toLowerCase();
  }
  return out;
}

export function constantCase ( name )
{
  return snakeCase( name ).toUpperCase();
}

const isUpper = c => c >= "A" && c <= "Z";
const isLower = c => c >= "a" && c <= "z";
const isDigit = c => c >= "0" && c <= "9";

// The GDScript form of a C# declaration, or null when it cannot be read. kind is one of class, struct,
// interface, enum, signal, callable, event, constructor, method, property, field, constant, operator, indexer.
// enumMembers lists an enum's values ({ name, value }); inInterface marks an interface's members, whose
// methods are abstract.
export function gdscriptDeclaration ( csharp, { enumMembers, inInterface } = {} )
{
  const lines = csharp.split( "\n" ).map( line => line.trim() ).filter( Boolean );
  const attributes = [];
  while ( lines.length && lines[ 0 ].startsWith( "[" ) ) attributes.push( ...splitAttributes( lines.shift() ) );
  let rest = lines.join( " " ).replace( /\s+/g, " " ).trim();
  if ( !rest ) return null;

  const flags = new Set();
  for ( ; ; )
  {
    const word = rest.match( /^([a-z]+)\s+/ )?.[ 1 ];
    if ( !word || !modifiers.has( word ) ) break;
    flags.add( word );
    rest = rest.slice( word.length ).trimStart();
  }
  const annotations = [];
  if ( attributes.some( a => a.name === "Tool" ) ) annotations.push( "@tool" );
  const static_ = flags.has( "static" ) ? "static " : "";
  // @export does not apply to a static variable.
  const export_ = attributes.some( a => a.name === "Export" ) && !static_ ? "@export " : "";
  const abstract = flags.has( "abstract" ) || inInterface ? "@abstract " : "";
  const signal = attributes.some( a => a.name === "Signal" );
  const finish = ( kind, text ) => ( { kind, text: [ ...annotations, text ].join( "\n" ) } );

  // Types
  const typeMatch = rest.match( /^(record struct|record class|class|struct|interface|enum|record)\s+(.*)$/ );
  if ( typeMatch )
  {
    if ( flags.has( "abstract" ) && !flags.has( "static" ) ) annotations.push( "@abstract" );
    return typeDeclaration( typeMatch[ 1 ], typeMatch[ 2 ], { enumMembers, finish, annotations } );
  }

  if ( /^delegate\s/.test( rest ) )
  {
    const [ returnType, after ] = readType( rest.slice( "delegate".length ).trim() );
    const { name, parameters } = readSignature( after );
    const short = name.split( "." ).pop();
    const params = gdParameters( parameters, new Set( genericNames( short ) ) );
    if ( signal || /EventHandler$/.test( short ) )
      return finish( "signal", `signal ${ safe( snakeCase( short.replace( /EventHandler$/, "" ) ) ) }(${ params })` );
    return finish( "callable", `# A Callable: func(${ params }) -> ${ gdType( returnType ) }` );
  }

  if ( flags.has( "event" ) )
  {
    const [ delegate, after ] = readType( rest );
    const name = after.trim();
    const generic = parseGeneric( delegate );
    const signalName = safe( snakeCase( name ) );
    if ( generic && /^(Action|EventHandler)$/.test( generic.name ) )
    {
      const args = generic.args.map( ( type, index ) => `${ argumentName( type, index ) }: ${ gdType( type ) }` );
      return finish( "signal", `signal ${ signalName }(${ args.join( ", " ) })` );
    }
    if ( delegate === "Action" ) return finish( "signal", `signal ${ signalName }()` );
    return { kind: "event", name: signalName, delegate, text: `signal ${ signalName }(…)` };
  }

  if ( /\boperator\b/.test( rest ) )
  {
    const conversion = flags.has( "implicit" ) || flags.has( "explicit" );
    return finish( "operator", conversion
      ? "# GDScript has no conversion operators: use the type's methods and properties."
      : "# GDScript has no operator overloading: use the type's methods." );
  }

  // Constructors: a name followed directly by its parameters
  const constructor = rest.match( /^([A-Za-z_][\w.]*)\s*\(/ );
  if ( constructor )
  {
    const { parameters } = readSignature( rest );
    return finish( "constructor", `func _init(${ gdParameters( parameters, new Set() ) }) -> void` );
  }

  const [ type, afterType ] = readType( rest );

  if ( /^this\s*\[/.test( afterType ) ) return finish( "indexer", "# GDScript has no indexers: use the type's methods." );

  // Properties (GDScript has no abstract variables)
  const property = afterType.match( /^([A-Za-z_][\w.]*)\s*\{(.*)\}\s*(?:=.*)?$/ );
  if ( property )
  {
    const accessors = property[ 2 ];
    const readOnly = !/\bset\b/.test( accessors ) || /\binit\b/.test( accessors );
    const name = property[ 1 ].split( "." ).pop();
    return finish( "property", `${ export_ }${ static_ }var ${ safe( snakeCase( name ) ) }: ${ gdType( type ) }${ readOnly ? "  # read-only" : "" }` );
  }

  // Methods
  if ( afterType.includes( "(" ) )
  {
    const { name, parameters, generics } = readSignature( afterType );
    const short = name.split( "." ).pop().replace( /<.*$/, "" );
    const known = new Set( generics );
    return finish( "method", `${ abstract }${ static_ }func ${ safe( snakeCase( short ) ) }(${ gdParameters( parameters, known ) }) -> ${ gdType( type, known ) }` );
  }

  // Fields and constants
  const field = afterType.match( /^([A-Za-z_]\w*)\s*(?:=\s*(.*))?$/ );
  if ( !field ) return null;
  if ( flags.has( "const" ) )
  {
    // Enum values combined with | are an int, not a value of the enum.
    const constantType = field[ 2 ]?.includes( "|" ) && !primitives.has( type ) ? "int" : gdType( type );
    const value = field[ 2 ] ? ` = ${ gdValue( field[ 2 ], gdType( type ) ) }` : "";
    return finish( "constant", `const ${ safe( constantCase( field[ 1 ] ) ) }: ${ constantType }${ value }` );
  }
  const readOnly = flags.has( "readonly" ) ? "  # read-only" : "";
  return finish( "field", `${ export_ }${ static_ }var ${ safe( snakeCase( field[ 1 ] ) ) }: ${ gdType( type ) }${ readOnly }` );
}

// Completes an event's signal from its delegate's C# declaration ("public delegate void X.ClosedEventHandler(InputUser user)").
export function signalDeclaration ( event, delegateCsharp )
{
  const delegate = gdscriptDeclaration( delegateCsharp );
  const parameters = delegate?.text.match( /\((.*)\)/ )?.[ 1 ] ?? "";
  return `signal ${ event.name }(${ parameters })`;
}

// A top-level type is a named class (class_name); a type nested in another ("InputUser.Options") is
// an inner class of it (class). An interface is an abstract class (@abstract, Godot 4.5).
function typeDeclaration ( keyword, rest, { enumMembers, finish, annotations } )
{
  const [ head ] = rest.split( /\s+where\s+/ );
  const colon = topLevelIndex( head, ":" );
  const fullName = ( colon < 0 ? head : head.slice( 0, colon ) ).trim().replace( /<.*$/, "" );
  const name = fullName.split( "." ).pop();
  const inner = fullName.includes( "." );
  const bases = colon < 0 ? [] : splitTopLevel( head.slice( colon + 1 ), "," ).map( b => b.trim() );
  if ( keyword === "enum" )
  {
    const members = ( enumMembers || [] ).map( ( { name: member, value } ) =>
      `\t${ safe( constantCase( member ) ) }${ value !== undefined && value !== "" ? ` = ${ value }` : "" },` );
    return finish( "enum", members.length ? `enum ${ name } {\n${ members.join( "\n" ) }\n}` : `enum ${ name } {}` );
  }
  const base = bases.map( b => cleanName( b ) ).find( b => !/^I[A-Z]/.test( b ) );
  const struct = keyword.includes( "struct" );
  const extends_ = !struct && base ? ` extends ${ base }` : "";
  if ( keyword === "interface" && !annotations.includes( "@abstract" ) ) annotations.push( "@abstract" );
  const kind = keyword === "interface" ? "interface" : struct ? "struct" : "class";
  return finish( kind, inner ? `class ${ name }${ extends_ }` : `class_name ${ name }${ extends_ }` );
}

// Parameters

function gdParameters ( parameters, generics )
{
  return parameters.map( parameter =>
  {
    let text = parameter.replace( /^\[[^\]]*\]\s*/, "" );
    let rest_ = false;
    for ( ; ; )
    {
      const word = text.match( /^(this|params|ref|out|in|scoped|readonly)\s+/ )?.[ 1 ];
      if ( !word ) break;
      if ( word === "params" ) rest_ = true;
      text = text.slice( word.length ).trimStart();
    }
    const equals = topLevelIndex( text, "=" );
    const declaration = ( equals < 0 ? text : text.slice( 0, equals ) ).trim();
    const fallback = equals < 0 ? null : text.slice( equals + 1 ).trim();
    const [ type, name ] = readType( declaration );
    const gdName = safe( snakeCase( ( name || "value" ).trim().replace( /^@/, "" ) ) );
    // A rest parameter is an untyped Array: GDScript does not allow a typed one (gdscript_basics.html#variadic-functions).
    if ( rest_ ) return `...${ gdName }: Array`;
    const gdTypeName = gdType( type, generics );
    let value = fallback === null ? null : gdValue( fallback, gdTypeName );
    if ( value === "null" ) value = emptyValue( gdTypeName ) ?? value;
    return `${ gdName }: ${ gdTypeName }${ value !== null ? ` = ${ value }` : "" }`;
  } ).join( ", " );
}

function argumentName ( type, index )
{
  const base = cleanName( type.replace( /<.*$/, "" ).replace( /\[\]$|\?$/g, "" ) );
  return primitives.has( base ) ? `arg${ index }` : safe( snakeCase( base.split( "." ).pop() ) );
}

// Types

export function gdType ( csharp, generics = new Set() )
{
  let type = csharp.trim().replace( /^global::/, "" );
  if ( !type ) return "Variant";
  if ( type.endsWith( "?" ) )
  {
    // A nullable value type (int?, Vector2?) can be null only as a Variant; a nullable class keeps its type.
    const inner = gdType( type.slice( 0, -1 ), generics );
    return valueTypes.test( inner ) ? "Variant" : inner;
  }
  if ( type.startsWith( "(" ) ) return "Array"; // tuple
  if ( type.endsWith( "]" ) )
  {
    const open = type.lastIndexOf( "[" );
    return typedArray( gdType( type.slice( 0, open ), generics ) );
  }
  const generic = parseGeneric( type );
  if ( generic )
  {
    const name = cleanName( generic.name );
    const args = generic.args.map( arg => gdType( arg, generics ) );
    if ( name === "Nullable" ) return valueTypes.test( args[ 0 ] ) ? "Variant" : args[ 0 ];
    if ( name === "Task" || name === "ValueTask" ) return args[ 0 ] ?? "void";
    if ( lists.has( name ) ) return typedArray( args[ 0 ] );
    if ( dictionaries.has( name ) ) return args.every( simpleType ) ? `Dictionary[${ args[ 0 ] }, ${ args[ 1 ] }]` : "Dictionary";
    if ( callables.has( name ) ) return "Callable";
    if ( name === "KeyValuePair" || name === "ValueTuple" || name === "Tuple" ) return "Array";
    return name;
  }
  const name = cleanName( type );
  if ( generics.has( name ) || /^T([A-Z]\w*)?$/.test( name ) ) return "Variant";
  if ( primitives.has( name ) ) return primitives.get( name );
  if ( name === "Task" || name === "ValueTask" ) return "void";
  if ( callables.has( name ) || /EventHandler$/.test( name ) ) return "Callable";
  if ( lists.has( name ) ) return "Array";
  if ( dictionaries.has( name ) ) return "Dictionary";
  return name;
}

function typedArray ( element )
{
  return simpleType( element ) && element !== "Variant" ? `Array[${ element }]` : "Array";
}

function simpleType ( type )
{
  return !/[[\]]/.test( type ) && type !== "void";
}

// Drops namespaces: "Godot.Collections.Array" → "Array", "System.Exception" → "Exception"; keeps nesting: "InputUser.Options".
function cleanName ( name )
{
  const parts = name.trim().replace( /^global::/, "" ).split( "." );
  while ( parts.length > 1 && namespaces.has( parts[ 0 ] ) ) parts.shift();
  return parts.join( "." );
}

function parseGeneric ( type )
{
  const open = type.indexOf( "<" );
  if ( open < 0 || !type.endsWith( ">" ) ) return null;
  return { name: type.slice( 0, open ), args: splitTopLevel( type.slice( open + 1, -1 ), "," ).map( arg => arg.trim() ) };
}

// Values: C# defaults and constants in GDScript's spelling. type is the value's GDScript type: a flags
// constant such as "SwitchPro | JoyConPair" names its type's values ("ControllerTypes.SWITCH_PRO | …").
function gdValue ( csharp, type )
{
  const value = csharp.trim();
  if ( type && !primitives.has( type ) && /^[\w.]+(\s*\|\s*[\w.]+)+$/.test( value ) )
    return value.split( "|" ).map( part => /^[A-Z]\w*$/.test( part.trim() )
      ? `${ type }.${ constantCase( part.trim() ) }` : gdValue( part ) ).join( " | " );
  if ( value === "default" || /^default\(.*\)$/.test( value ) || value === "null" ) return "null";
  if ( /^-?[\d.]+(e[+-]?\d+)?[fFdDmMlLuU]*$/.test( value ) ) return value.replace( /[fFdDmMlLuU]+$/, "" );
  const special = { "float.PositiveInfinity": "INF", "double.PositiveInfinity": "INF", "float.NegativeInfinity": "-INF",
    "double.NegativeInfinity": "-INF", "float.NaN": "NAN", "double.NaN": "NAN", "Mathf.Pi": "PI", "Mathf.Tau": "TAU" };
  if ( special[ value ] ) return special[ value ];
  const member = value.match( /^([A-Za-z_][\w.]*)\.([A-Z]\w*)$/ );
  if ( member ) return `${ cleanName( member[ 1 ] ) }.${ constantCase( member[ 2 ] ) }`;
  const created = value.match( /^new ([A-Za-z_][\w.]*)\((.*)\)$/ );
  if ( created ) return `${ cleanName( created[ 1 ] ) }(${ created[ 2 ] })`;
  return value;
}

// Reading C#

// Reads a type at the start of text: "Dictionary<string, int> name" → [ "Dictionary<string, int>", "name" ].
function readType ( text )
{
  let depth = 0, i = 0;
  for ( ; i < text.length; i++ )
  {
    const c = text[ i ];
    if ( "<([".includes( c ) ) depth++;
    else if ( ">)]".includes( c ) ) depth--;
    else if ( c === " " && depth === 0 )
    {
      // "int []" or "Type ?" keep their suffix; a comma inside a tuple was handled by depth.
      if ( /^\s*[?[]/.test( text.slice( i ) ) ) continue;
      break;
    }
  }
  return [ text.slice( 0, i ).replace( /\s+/g, "" ).replace( /,/g, ", " ), text.slice( i ).trim() ];
}

// Reads "Name<T>(parameters) where …": the name, its type parameters and its parameter list.
function readSignature ( text )
{
  const open = text.indexOf( "(" );
  const head = text.slice( 0, open ).trim();
  let depth = 0, close = open;
  for ( ; close < text.length; close++ )
  {
    if ( text[ close ] === "(" ) depth++;
    else if ( text[ close ] === ")" && --depth === 0 ) break;
  }
  const inner = text.slice( open + 1, close ).trim();
  return {
    name: head.replace( /<.*>$/, "" ),
    generics: genericNames( head ),
    parameters: inner ? splitTopLevel( inner, "," ).map( p => p.trim() ) : [],
  };
}

function genericNames ( head )
{
  const match = head.match( /<(.*)>$/ );
  return match ? splitTopLevel( match[ 1 ], "," ).map( name => name.trim().replace( /^(in|out)\s+/, "" ) ) : [];
}

function splitTopLevel ( text, separator )
{
  const parts = [];
  let depth = 0, quote = null, start = 0;
  for ( let i = 0; i < text.length; i++ )
  {
    const c = text[ i ];
    if ( quote ) { if ( c === quote && text[ i - 1 ] !== "\\" ) quote = null; continue; }
    if ( c === "\"" || c === "'" ) quote = c;
    else if ( "<([{".includes( c ) ) depth++;
    else if ( ">)]}".includes( c ) ) depth--;
    else if ( c === separator && depth === 0 ) { parts.push( text.slice( start, i ) ); start = i + 1; }
  }
  parts.push( text.slice( start ) );
  return parts;
}

function topLevelIndex ( text, character )
{
  let depth = 0, quote = null;
  for ( let i = 0; i < text.length; i++ )
  {
    const c = text[ i ];
    if ( quote ) { if ( c === quote && text[ i - 1 ] !== "\\" ) quote = null; continue; }
    if ( c === "\"" || c === "'" ) quote = c;
    else if ( "<([{".includes( c ) ) depth++;
    else if ( ">)]}".includes( c ) ) depth--;
    else if ( c === character && depth === 0 ) return i;
  }
  return -1;
}

function splitAttributes ( line )
{
  // "[Export(PropertyHint.Range, \"0,1\")]" or "[Tool, GlobalClass]" → [{ name: "Export" }, …]
  return splitTopLevel( line.replace( /^\[|\]$/g, "" ), "," )
    .map( part => ( { name: part.trim().replace( /\(.*$/s, "" ).replace( /Attribute$/, "" ) } ) );
}
