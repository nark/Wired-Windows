// Made by a script from the list of the Mac client (EmojiLibrary.swift) and the names of Unicode. The French words are ours.
namespace Wired.ViewModels;

/// <summary>An emoji, and the words by which one looks for it.</summary>
public sealed record Emoji(string Text, string Words)
{
    public override string ToString() => Text;
}

/// <summary>The emojis one can choose, by kind. Without the shades of skin, as on the Mac.</summary>
public static class Emojis
{
    public static IReadOnlyList<(string Name, IReadOnlyList<Emoji> All)> Kinds { get; } =
    [
        ("smileys", Read("""
            😀	grinning face sourire content heureux
            😃	smiling face with open mouth sourire content heureux
            😄	smiling face with open mouth and smiling eyes sourire content heureux
            😁	grinning face with smiling eyes sourire content heureux
            😆	smiling face with open mouth and tightly-closed eyes rire rigoler mdr
            😅	smiling face with open mouth and cold sweat rire rigoler mdr
            🤣	rolling on the floor laughing rire rigoler mdr
            😂	face with tears of joy rire rigoler mdr
            🙂	slightly smiling face sourire content heureux
            🙃	upside-down face
            🫠	melting face
            😉	winking face clin oeil œil
            😊	smiling face with smiling eyes sourire content heureux
            😇	smiling face with halo ange
            🥰	smiling face with smiling eyes and three hearts amour coeur cœur aimer
            😍	smiling face with heart-shaped eyes amour coeur cœur aimer
            🤩	grinning face with star eyes
            😘	face throwing a kiss amour coeur cœur aimer bisou baiser
            😗	kissing face bisou baiser
            ☺️	white smiling face sourire content heureux
            😚	kissing face with closed eyes bisou baiser
            😙	kissing face with smiling eyes bisou baiser
            🥲	smiling face with tear triste pleurer larme
            😋	face savouring delicious food
            😛	face with stuck-out tongue
            😜	face with stuck-out tongue and winking eye clin oeil œil
            🤪	grinning face with one large and one small eye
            😝	face with stuck-out tongue and tightly-closed eyes
            🤑	money-mouth face argent
            🤗	hugging face
            🤭	smiling face with smiling eyes and hand covering mouth
            🫢	face with open eyes and hand over mouth
            🫣	face with peeking eye
            🤫	face with finger covering closed lips
            🤔	thinking face penser réfléchir
            🫡	saluting face
            🤐	zipper-mouth face
            🤨	face with one eyebrow raised
            😐	neutral face
            😑	expressionless face
            😶	face without mouth
            🫥	dotted line face
            😏	smirking face
            😒	unamused face
            🙄	face with rolling eyes
            😬	grimacing face
            🤥	lying face
            🫨	shaking face
            😌	relieved face
            😔	pensive face triste pleurer larme
            😪	sleepy face dormir sommeil fatigué
            🤤	drooling face
            😴	sleeping face dormir sommeil fatigué
            😷	face with medical mask malade
            🤒	face with thermometer malade
            🤕	face with head-bandage malade
            🤢	nauseated face malade
            🤮	face with open mouth vomiting malade
            🤧	sneezing face malade
            🥵	overheated face chaud
            🥶	freezing face neige froid hiver
            🥴	face with uneven eyes and wavy mouth
            😵	dizzy face
            🤯	shocked face with exploding head surprise surpris étonné
            🤠	face with cowboy hat
            🥳	face with party horn and party hat fête anniversaire
            🥸	disguised face
            😎	smiling face with sunglasses lunettes cool soleil beau temps été
            🤓	nerd face lunettes cool
            🧐	face with monocle penser réfléchir
            😕	confused face
            🫤	face with diagonal mouth
            😟	worried face
            🙁	slightly frowning face triste pleurer larme
            ☹️	white frowning face triste pleurer larme
            😮	face with open mouth surprise surpris étonné
            😯	hushed face surprise surpris étonné
            😲	astonished face surprise surpris étonné
            😳	flushed face surprise surpris étonné
            🥺	face with pleading eyes
            😦	frowning face with open mouth
            😧	anguished face peur effrayé
            😨	fearful face peur effrayé
            😰	face with open mouth and cold sweat peur effrayé
            😥	disappointed but relieved face triste pleurer larme
            😢	crying face triste pleurer larme
            😭	loudly crying face triste pleurer larme
            😱	face screaming in fear peur effrayé
            😖	confounded face
            😣	persevering face
            😞	disappointed face triste pleurer larme
            😓	face with cold sweat
            😩	weary face dormir sommeil fatigué
            😫	tired face dormir sommeil fatigué
            🥱	yawning face dormir sommeil fatigué
            😤	face with look of triumph colère fâché énervé
            😡	pouting face colère fâché énervé
            😠	angry face colère fâché énervé
            🤬	serious face with symbols covering mouth colère fâché énervé
            😈	smiling face with horns diable
            👿	imp colère fâché énervé diable
            💀	skull mort crâne
            ☠️	skull and crossbones mort crâne
            💩	pile of poo caca
            🤡	clown face clown
            👹	japanese ogre
            👺	japanese goblin
            👻	ghost peur effrayé
            👽	extraterrestrial alien alien extraterrestre
            👾	alien monster alien extraterrestre
            🤖	robot face robot
            😺	smiling cat face with open mouth sourire content heureux chat
            😸	grinning cat face with smiling eyes
            😹	cat face with tears of joy rire rigoler mdr
            😻	smiling cat face with heart-shaped eyes amour coeur cœur aimer
            😼	cat face with wry smile
            😽	kissing cat face with closed eyes bisou baiser
            🙀	weary cat face surprise surpris étonné
            😿	crying cat face triste pleurer larme
            😾	pouting cat face colère fâché énervé
            💋	kiss mark bisou baiser
            💌	love letter lettre courrier message
            💘	heart with arrow amour coeur cœur aimer
            💝	heart with ribbon amour coeur cœur aimer
            💖	sparkling heart amour coeur cœur aimer
            💗	growing heart amour coeur cœur aimer
            💓	beating heart amour coeur cœur aimer
            💞	revolving hearts amour coeur cœur aimer
            💕	two hearts amour coeur cœur aimer
            💟	heart decoration
            ❣️	heavy heart exclamation mark ornament
            💔	broken heart amour coeur cœur aimer
            ❤️‍🔥	heavy black heart fire
            ❤️‍🩹	heavy black heart adhesive bandage
            ❤️	heavy black heart amour coeur cœur aimer
            🧡	orange heart amour coeur cœur aimer
            💛	yellow heart amour coeur cœur aimer
            💚	green heart amour coeur cœur aimer
            💙	blue heart amour coeur cœur aimer
            🩵	light blue heart
            💜	purple heart amour coeur cœur aimer
            🖤	black heart amour coeur cœur aimer
            🩶	grey heart
            🤍	white heart amour coeur cœur aimer
            🤎	brown heart amour coeur cœur aimer
            💯	hundred points symbol cent parfait
            💢	anger symbol
            💥	collision symbol
            💫	dizzy symbol
            💦	splashing sweat symbol
            💨	dash symbol
            🕳️	hole
            💬	speech balloon lettre courrier message
            💭	thought balloon penser réfléchir
            💤	sleeping symbol dormir sommeil fatigué
            ✨	sparkles étoile brille
            🔥	fire feu
            🗣️	speaking head in silhouette parler
            🗨️	left speech bubble bulle message
            🗯️	right anger bubble colère bulle
            🥹	face holding back tears ému larme
            🩷	pink heart cœur coeur rose
            """)),
        ("people", Read("""
            👋	waving hand sign main bonjour salut coucou
            🤚	raised back of hand main bonjour salut coucou
            🖐️	raised hand with fingers splayed main bonjour salut coucou
            ✋	raised hand main bonjour salut coucou
            🖖	raised hand with part between middle and ring fingers
            🫱	rightwards hand
            🫲	leftwards hand
            🫳	palm down hand
            🫴	palm up hand
            👌	ok hand sign pouce oui accord bien
            🤌	pinched fingers
            🤏	pinching hand
            ✌️	victory hand
            🤞	hand with index and middle fingers crossed
            🫰	hand with index finger and thumb crossed
            🤟	i love you hand sign
            🤘	sign of the horns
            🤙	call me hand
            👈	white left pointing backhand index
            👉	white right pointing backhand index
            👆	white up pointing backhand index
            🖕	reversed hand with middle finger extended
            👇	white down pointing backhand index
            ☝️	white up pointing index
            🫵	index pointing at the viewer
            👍	thumbs up sign pouce oui accord bien
            👎	thumbs down sign non mauvais
            ✊	raised fist
            👊	fisted hand sign
            🤛	left-facing fist
            🤜	right-facing fist
            👏	clapping hands sign bravo applaudir
            🙌	person raising both hands in celebration bravo applaudir
            🫶	heart hands
            👐	open hands sign
            🤲	palms up together
            🤝	handshake main bonjour salut coucou
            🙏	person with folded hands merci prier svp
            ✍️	writing hand écrire stylo crayon
            💅	nail polish
            🤳	selfie
            💪	flexed biceps muscle fort
            🦾	mechanical arm
            🦿	mechanical leg
            🦵	leg
            🦶	foot
            👂	ear
            🦻	ear with hearing aid
            👃	nose
            🧠	brain
            🫀	anatomical heart
            🫁	lungs
            🦷	tooth
            🦴	bone
            👀	eyes yeux regarder voir
            👁️	eye yeux regarder voir
            👅	tongue
            👄	mouth
            🫦	biting lip
            👶	baby bébé enfant
            🧒	child bébé enfant
            👦	boy bébé enfant
            👧	girl bébé enfant
            🧑	adult
            👱	person with blond hair
            👨	man
            🧔	bearded person
            👩	woman
            🧓	older adult
            👴	older man
            👵	older woman
            🙍	person frowning
            🙎	person with pouting face
            🙅	face with no good gesture non mauvais
            🙆	face with ok gesture
            💁	information desk person
            🙋	happy person raising one hand
            🧏	deaf person
            🙇	person bowing deeply
            🤦	face palm
            🤷	shrug question
            💆	face massage
            💇	haircut
            🚶	pedestrian
            🧍	standing person
            🧎	kneeling person
            🏃	runner
            💃	dancer
            🕺	man dancing
            🕴️	man in business suit levitating
            👯	woman with bunny ears
            🧖	person in steamy room
            🧗	person climbing
            🏋️	weight lifter
            🤸	person doing cartwheel
            ⛹️	person with ball
            🤺	fencer
            🤼	wrestlers
            🤽	water polo
            🤾	handball
            🤹	juggling
            🧘	person in lotus position
            🛀	bath
            🛌	sleeping accommodation dormir sommeil fatigué
            👫	man and woman holding hands
            👬	two men holding hands
            👭	two women holding hands
            💑	couple with heart
            💏	kiss
            👨‍👩‍👦	man woman boy
            👨‍👩‍👧	man woman girl
            👨‍👩‍👧‍👦	man woman girl boy
            👪	family famille
            🎅	father christmas père noël
            🏊	swimmer
            👣	footprints pas traces
            👤	bust in silhouette personne
            👥	busts in silhouette personnes groupe
            👮	police officer police
            👰	bride with veil mariée
            👲	man with gua pi mao
            👳	man with turban
            👷	construction worker
            👸	princess reine princesse
            👼	baby angel ange bébé
            💂	guardsman
            🕵️	sleuth or spy détective
            🤰	pregnant woman enceinte
            🤱	breast-feeding
            🤴	prince roi prince
            🤵	man in tuxedo marié
            🤶	mother christmas mère noël
            🥷	ninja ninja
            🦸	superhero héros
            🦹	supervillain
            🧌	troll
            🧕	person with headscarf
            🧙	mage magicien sorcier
            🧚	fairy fée
            🧛	vampire vampire
            🧜	merperson sirène
            🧝	elf
            🧞	genie
            🧟	zombie zombie
            🩸	drop of blood sang
            🫂	people hugging câlin
            🫃	pregnant man
            🫄	pregnant person
            🫅	person with crown
            🫷	leftwards pushing hand
            🫸	rightwards pushing hand
            """)),
        ("animals", Read("""
            🐶	dog face chien
            🐱	cat face chat
            🐭	mouse face souris
            🐹	hamster face
            🐰	rabbit face lapin
            🦊	fox face renard
            🐻	bear face ours
            🐼	panda face ours
            🐻‍❄️	bear face snowflake
            🐨	koala ours
            🐯	tiger face lion tigre
            🦁	lion face lion tigre
            🐮	cow face vache
            🐷	pig face cochon
            🐸	frog face grenouille
            🐵	monkey face singe
            🙈	see-no-evil monkey singe
            🙉	hear-no-evil monkey singe
            🙊	speak-no-evil monkey singe
            🐔	chicken poule poulet
            🐧	penguin oiseau
            🐦	bird oiseau
            🐤	baby chick poule poulet
            🦆	duck oiseau
            🦅	eagle oiseau
            🦉	owl oiseau
            🦇	bat
            🐺	wolf face
            🐗	boar
            🐴	horse face
            🦄	unicorn face
            🫏	donkey
            🦋	butterfly papillon
            🐛	bug insecte bug
            🐌	snail
            🐞	lady beetle insecte
            🐜	ant insecte
            🪲	beetle
            🦟	mosquito
            🦗	cricket
            🕷️	spider araignée
            🦂	scorpion
            🐢	turtle tortue
            🐍	snake serpent
            🦎	lizard
            🦖	t-rex
            🦕	sauropod
            🐙	octopus
            🦑	squid
            🦐	shrimp
            🦞	lobster
            🦀	crab
            🪸	coral
            🐡	blowfish poisson
            🐟	fish poisson
            🐠	tropical fish poisson
            🐬	dolphin baleine dauphin
            🦭	seal
            🐳	spouting whale baleine dauphin
            🐋	whale baleine dauphin
            🦈	shark
            🐊	crocodile
            🐅	tiger lion tigre
            🐆	leopard
            🦓	zebra face
            🦍	gorilla
            🦧	orangutan
            🦣	mammoth
            🐘	elephant
            🦛	hippopotamus
            🦏	rhinoceros
            🐪	dromedary camel
            🐫	bactrian camel
            🦒	giraffe face
            🦘	kangaroo
            🦬	bison
            🐃	water buffalo
            🐂	ox
            🐄	cow vache
            🐎	horse
            🐖	pig cochon
            🐏	ram
            🐑	sheep
            🦙	llama
            🐐	goat
            🦌	deer
            🐕	dog chien
            🐩	poodle chien
            🦮	guide dog chien
            🐕‍🦺	dog safety vest
            🐈	cat chat
            🐈‍⬛	cat black large square chat
            🪶	feather
            🐓	rooster poule poulet
            🦃	turkey
            🦤	dodo
            🦚	peacock
            🦜	parrot
            🦢	swan
            🦩	flamingo
            🕊️	dove of peace oiseau
            🐇	rabbit lapin
            🦝	raccoon
            🦨	skunk
            🦡	badger
            🦫	beaver
            🦦	otter
            🦥	sloth
            🐁	mouse souris
            🐀	rat
            🐿️	chipmunk
            🦔	hedgehog
            🌵	cactus
            🎄	christmas tree arbre forêt
            🌲	evergreen tree arbre forêt
            🌳	deciduous tree arbre forêt
            🌴	palm tree arbre forêt
            🪵	wood
            🌱	seedling plante feuille jardin
            🌿	herb plante feuille jardin
            ☘️	shamrock
            🍀	four leaf clover plante feuille jardin
            🎍	pine decoration
            🪴	potted plant plante feuille jardin
            🎋	tanabata tree
            🍃	leaf fluttering in wind plante feuille jardin
            🍂	fallen leaf plante feuille jardin
            🍁	maple leaf plante feuille jardin
            🪺	nest with eggs
            🪹	empty nest
            🍄	mushroom
            🌾	ear of rice
            💐	bouquet fleur
            🌷	tulip fleur
            🌹	rose fleur
            🥀	wilted flower fleur
            🪷	lotus
            🌺	hibiscus fleur
            🌸	cherry blossom fleur
            🌼	blossom fleur
            🌻	sunflower fleur
            🌞	sun with face soleil beau temps été
            🌝	full moon with face lune nuit
            🌛	first quarter moon with face lune nuit
            🌜	last quarter moon with face
            🌚	new moon with face lune nuit
            🌕	full moon symbol lune nuit
            🌖	waning gibbous moon symbol
            🌗	last quarter moon symbol
            🌘	waning crescent moon symbol
            🌑	new moon symbol
            🌒	waxing crescent moon symbol
            🌓	first quarter moon symbol
            🌔	waxing gibbous moon symbol
            🌙	crescent moon lune nuit
            🌟	glowing star étoile
            ⭐	white medium star étoile
            🌠	shooting star étoile
            🌌	milky way
            ☁️	cloud
            ⛅	sun behind cloud
            🌤️	white sun with small cloud soleil beau temps été
            🌈	rainbow arc-en-ciel
            ☔	umbrella with rain drops pluie orage
            ⚡	high voltage sign pluie orage
            ❄️	snowflake neige froid hiver
            🌊	water wave plage mer
            🌀	cyclone
            🌪️	cloud with tornado
            ☀️	black sun with rays soleil beau temps été
            ☃️	snowman neige bonhomme hiver
            ☄️	comet comète
            ⛄	snowman without snow neige bonhomme hiver
            ⛈️	thunder cloud and rain orage pluie
            🌡️	thermometer chaud température
            🌥️	white sun behind cloud
            🌦️	white sun behind cloud with rain pluie soleil
            🌧️	cloud with rain pluie
            🌨️	cloud with snow neige hiver
            🌩️	cloud with lightning orage éclair
            🌫️	fog brouillard
            🌬️	wind blowing face vent
            🐉	dragon dragon
            🐒	monkey singe
            🐚	spiral shell
            🐝	honeybee abeille
            🐣	hatching chick oiseau poule poulet
            🐥	front-facing baby chick poussin
            🐲	dragon face
            🐽	pig nose
            🐾	paw prints pattes
            💧	droplet eau goutte
            🕸️	spider web araignée toile
            🦠	microbe virus
            🪐	ringed planet planète
            🪨	rock pierre rocher
            🪰	fly mouche
            🪱	worm ver
            🪳	cockroach
            🪻	hyacinth
            🪼	jellyfish
            🪽	wing
            🪿	goose
            🫎	moose
            """)),
        ("food", Read("""
            🍎	red apple pomme fruit
            🍐	pear pomme fruit
            🍊	tangerine pomme fruit orange
            🍋	lemon pomme fruit citron
            🍌	banana pomme fruit banane
            🍉	watermelon pomme fruit
            🍇	grapes pomme fruit
            🍓	strawberry pomme fruit fraise cerise
            🫐	blueberries
            🍈	melon
            🍒	cherries pomme fruit fraise cerise
            🍑	peach pomme fruit
            🥭	mango
            🍍	pineapple pomme fruit
            🥥	coconut
            🥝	kiwifruit pomme fruit
            🍅	tomato tomate
            🫒	olive
            🍆	aubergine
            🥑	avocado
            🥦	broccoli carotte légume
            🥬	leafy green carotte légume
            🥒	cucumber carotte légume
            🌶️	hot pepper
            🫑	bell pepper
            🌽	ear of maize carotte légume
            🥕	carrot carotte légume
            🫛	pea pod
            🧄	garlic
            🧅	onion
            🥔	potato
            🍠	roasted sweet potato
            🫘	beans
            🌰	chestnut
            🥜	peanuts
            🍞	bread pain
            🥐	croissant pain
            🥖	baguette bread pain
            🫓	flatbread
            🥨	pretzel
            🥯	bagel
            🧀	cheese wedge fromage
            🥚	egg oeuf œuf
            🍳	cooking oeuf œuf
            🧈	butter
            🥞	pancakes
            🧇	waffle
            🥓	bacon viande
            🥩	cut of meat viande
            🍗	poultry leg poule poulet
            🍖	meat on bone viande
            🌭	hot dog
            🍔	hamburger hamburger frites
            🍟	french fries hamburger frites
            🍕	slice of pizza pizza
            🫔	tamale
            🥙	stuffed flatbread
            🧆	falafel
            🌮	taco
            🌯	burrito
            🥗	green salad
            🥘	shallow pan of food
            🫕	fondue
            🥫	canned food
            🍝	spaghetti
            🍜	steaming bowl
            🍲	pot of food
            🍛	curry and rice
            🍣	sushi poisson
            🍱	bento box
            🥟	dumpling
            🦪	oyster
            🍤	fried shrimp
            🍙	rice ball
            🍚	cooked rice
            🍘	rice cracker
            🍥	fish cake with swirl design
            🥮	moon cake
            🍢	oden
            🧁	cupcake gâteau dessert
            🍰	shortcake gâteau dessert
            🎂	birthday cake fête anniversaire gâteau dessert
            🍮	custard gâteau dessert
            🍭	lollipop chocolat bonbon
            🍬	candy chocolat bonbon
            🍫	chocolate bar chocolat bonbon
            🍿	popcorn film cinéma
            🍩	doughnut gâteau dessert
            🍪	cookie gâteau dessert
            🍯	honey pot
            🧃	beverage box
            🥤	cup with straw boire verre
            🧋	bubble tea
            ☕	hot beverage café thé
            🫖	teapot
            🍵	teacup without handle café thé
            🧉	mate drink
            🍺	beer mug bière
            🍻	clinking beer mugs bière
            🥂	clinking glasses fête anniversaire
            🍷	wine glass vin
            🫗	pouring liquid
            🥃	tumbler glass boire verre
            🍸	cocktail glass boire verre
            🍹	tropical drink boire verre
            🍾	bottle with popping cork fête anniversaire vin
            🧊	ice cube
            🥄	spoon
            🍴	fork and knife
            🍽️	fork and knife with plate
            🥢	chopsticks
            🧂	salt shaker
            🍏	green apple pomme fruit
            🍡	dango
            🍦	soft ice cream glace
            🍧	shaved ice glace
            🍨	ice cream glace
            🍶	sake bottle and cup saké
            🍼	baby bottle biberon
            🔪	hocho couteau
            🥛	glass of milk boire verre lait
            🥠	fortune cookie biscuit
            🥡	takeout box repas
            🥣	bowl with spoon bol céréales
            🥧	pie tarte
            🥪	sandwich sandwich
            🫙	jar
            🫚	ginger root
            """)),
        ("travel", Read("""
            🚗	automobile voiture auto
            🚕	taxi voiture auto
            🚙	recreational vehicle voiture auto
            🚌	bus
            🚎	trolleybus
            🏎️	racing car voiture auto
            🚓	police car
            🚑	ambulance
            🚒	fire engine feu
            🚐	minibus
            🛻	pickup truck
            🚚	delivery truck
            🚛	articulated lorry
            🚜	tractor
            🏍️	racing motorcycle
            🛵	motor scooter
            🛺	auto rickshaw
            🚲	bicycle vélo
            🛴	scooter
            🛹	skateboard
            🛼	roller skate
            🛣️	motorway
            ⛽	fuel pump
            🚨	police cars revolving light attention danger
            🚥	horizontal traffic light
            🚦	vertical traffic light
            🛑	octagonal sign
            🚧	construction sign
            ⚓	anchor
            🪝	hook
            ⛵	sailboat bateau
            🚤	speedboat bateau
            🛥️	motor boat bateau
            🛳️	passenger ship
            ⛴️	ferry
            🚢	ship bateau
            ✈️	airplane avion
            🛩️	small airplane
            🪂	parachute
            💺	seat
            🚁	helicopter
            🛰️	satellite fusée espace
            🚀	rocket fusée espace
            🛸	flying saucer fusée espace alien extraterrestre
            🌍	earth globe europe-africa
            🌎	earth globe americas
            🌏	earth globe asia-australia
            🗺️	world map
            🧭	compass
            🏔️	snow capped mountain montagne
            ⛰️	mountain montagne
            🌋	volcano
            🗻	mount fuji montagne
            🏕️	camping
            🏖️	beach with umbrella plage mer vacances valise
            🏜️	desert
            🏝️	desert island plage mer
            🏞️	national park
            🏟️	stadium
            🏛️	classical building
            🏗️	building construction
            🧱	brick
            🛖	hut
            🏘️	house buildings
            🏚️	derelict house building maison
            🏠	house building maison
            🏡	house with garden maison
            🏢	office building ville immeuble
            🏣	japanese post office
            🏤	european post office
            🏥	hospital
            🏦	bank
            🏨	hotel
            🏩	love hotel
            🏪	convenience store
            🏫	school
            🏬	department store
            🏭	factory
            🏯	japanese castle
            🏰	european castle
            💒	wedding
            🗼	tokyo tower
            🗽	statue of liberty
            ⛪	church
            🕌	mosque
            🛕	hindu temple
            🕍	synagogue
            ⛩️	shinto shrine
            🕋	kaaba
            ⛲	fountain
            ⛺	tent
            🌁	foggy
            🌃	night with stars lune nuit
            🏙️	cityscape ville immeuble
            🌄	sunrise over mountains
            🌅	sunrise soleil beau temps été
            🌆	cityscape at dusk ville immeuble
            🌇	sunset over buildings
            🌉	bridge at night
            🌌	milky way
            🎠	carousel horse
            🎡	ferris wheel
            🎢	roller coaster
            🎪	circus tent
            🚂	steam locomotive train métro
            🚃	railway car
            🚄	high-speed train train métro
            🚅	high-speed train with bullet nose
            🚆	train train métro
            🚇	metro train métro
            🚈	light rail
            🚉	station
            🚊	tram train métro
            🚝	monorail
            🚞	mountain railway
            🚋	tram car
            🚍	oncoming bus
            ⛱️	umbrella on ground
            🗾	silhouette of japan
            🎑	moon viewing ceremony
            ⌚	watch montre heure
            ⌛	hourglass temps sablier
            ⏰	alarm clock horloge heure réveil
            ⏱️	stopwatch chronomètre
            ⏲️	timer clock minuteur
            ⏳	hourglass with flowing sand temps sablier
            ♨️	hot springs chaud
            🌐	globe with meridians internet monde
            🏮	izakaya lantern
            💈	barber pole coiffeur
            🕰️	mantelpiece clock
            🗿	moyai statue
            🚏	bus stop
            🚔	oncoming police car police voiture
            🚖	oncoming taxi
            🚘	oncoming automobile
            🚟	suspension railway
            🚠	mountain cableway
            🚡	aerial tramway
            🛎️	bellhop bell
            🛝	playground slide
            🛞	wheel roue
            🛟	ring buoy bouée
            🛤️	railway track
            🛫	airplane departure avion
            🛬	airplane arriving avion
            🛶	canoe canoë
            """)),
        ("activities", Read("""
            ⚽	soccer ball ballon foot sport
            🏀	basketball and hoop ballon foot sport
            🏈	american football ballon foot sport
            ⚾	baseball
            🥎	softball
            🎾	tennis racquet and ball ballon foot sport
            🏐	volleyball ballon foot sport
            🏉	rugby football ballon foot sport
            🥏	flying disc
            🎱	billiards
            🏓	table tennis paddle and ball
            🏸	badminton racquet and shuttlecock
            🏒	ice hockey stick and puck
            🏑	field hockey stick and ball
            🥍	lacrosse stick and ball
            🏏	cricket bat and ball
            🪃	boomerang
            🥅	goal net
            ⛳	flag in hole
            🪁	kite
            🏹	bow and arrow
            🎣	fishing pole and fish poisson
            🤿	diving mask
            🥊	boxing glove
            🥋	martial arts uniform
            🎽	running shirt with sash
            🛹	skateboard
            🛼	roller skate
            🛷	sled
            ⛸️	ice skate
            🥌	curling stone
            🎿	ski and ski boot
            ⛷️	skier neige froid hiver
            🏂	snowboarder
            🏋️	weight lifter
            🤼	wrestlers
            🤸	person doing cartwheel
            🤺	fencer
            🏇	horse racing
            ⛹️	person with ball
            🤾	handball
            🏌️	golfer
            🏄	surfer
            🚣	rowboat
            🧗	person climbing
            🚵	mountain bicyclist
            🚴	bicyclist vélo
            🏆	trophy bravo applaudir
            🥇	first place medal bravo applaudir
            🥈	second place medal
            🥉	third place medal
            🏅	sports medal
            🎖️	military medal
            🏵️	rosette
            🎗️	reminder ribbon
            🎫	ticket
            🎟️	admission tickets
            🎪	circus tent
            🤹	juggling
            🎭	performing arts
            🩰	ballet shoes
            🎨	artist palette peinture art
            🎬	clapper board film cinéma
            🎤	microphone musique
            🎧	headphone musique
            🎼	musical score
            🎹	musical keyboard musique
            🥁	drum with drumsticks musique
            🪘	long drum
            🎷	saxophone
            🎺	trumpet musique
            🪗	accordion
            🎸	guitar musique
            🪕	banjo
            🎻	violin musique
            🪈	flute
            🎲	game die jeu
            ♟️	black chess pawn jeu
            🎯	direct hit jeu
            🎳	bowling
            🎮	video game jeu
            🕹️	joystick jeu
            🎰	slot machine
            🧩	jigsaw puzzle piece
            🪀	yo-yo
            🧸	teddy bear
            🪆	nesting dolls
            🖼️	frame with picture
            🧵	spool of thread
            🪡	sewing needle
            🧶	ball of yarn
            🪢	knot
            🎊	confetti ball fête anniversaire
            🎉	party popper fête anniversaire
            🎈	balloon fête anniversaire
            🎀	ribbon
            🎁	wrapped present fête anniversaire cadeau
            🎑	moon viewing ceremony
            🧧	red gift envelope
            ♠️	black spade suit pique
            ♣️	black club suit trèfle
            ♥️	black heart suit cœur
            🀄	mahjong tile red dragon mahjong
            🃏	playing card black joker joker
            🎆	fireworks feu artifice
            🎇	firework sparkler feu artifice
            🎎	japanese dolls poupées
            🎏	carp streamer
            🎐	wind chime
            🎙️	studio microphone micro
            🎚️	level slider
            🎛️	control knobs
            🎞️	film frames film
            🎴	flower playing cards
            🔫	pistol pistolet eau
            🧨	firecracker pétard
            🪄	magic wand baguette magique
            🪅	pinata piñata fête
            🪇	maracas
            🪩	mirror ball disco danse
            """)),
        ("objects", Read("""
            👓	eyeglasses
            🕶️	dark sunglasses lunettes cool
            🥽	goggles
            🌂	closed umbrella
            ☂️	umbrella pluie orage
            👔	necktie
            👕	t-shirt vêtement
            👖	jeans vêtement
            🧣	scarf
            🧤	gloves
            🧥	coat
            🧦	socks
            👗	dress vêtement
            👘	kimono
            🥻	sari
            🩱	one-piece swimsuit
            🩲	briefs
            🩳	shorts
            👙	bikini
            👚	womans clothes
            🪭	folding hand fan
            👛	purse
            👜	handbag
            👝	pouch
            🎒	school satchel
            🧳	luggage vacances valise
            👒	womans hat
            🎓	graduation cap
            🪖	military helmet
            ⛑️	helmet with white cross
            👑	crown roi couronne
            💍	ring
            💎	gem stone
            🔮	crystal ball
            🪬	hamsa
            🧿	nazar amulet
            🎃	jack-o-lantern peur effrayé
            🪔	diya lamp
            💡	electric light bulb idée ampoule lumière
            🔦	electric torch idée ampoule lumière
            🕯️	candle
            📱	mobile phone téléphone
            💻	personal computer ordinateur
            ⌨️	keyboard ordinateur
            🖥️	desktop computer ordinateur
            🖨️	printer
            🖱️	three button mouse souris
            🖲️	trackball
            💾	floppy disk
            💿	optical disc
            📷	camera photo appareil
            📸	camera with flash photo appareil
            📹	video camera
            🎥	movie camera film cinéma
            📺	television télévision
            📻	radio
            📠	fax machine
            ☎️	black telephone téléphone
            📞	telephone receiver téléphone
            📟	pager
            🔋	battery
            🪫	low battery
            🔌	electric plug
            🧯	fire extinguisher
            🛢️	oil drum
            💰	money bag argent
            💴	banknote with yen sign
            💵	banknote with dollar sign argent
            💶	banknote with euro sign argent
            💷	banknote with pound sign
            💸	money with wings argent
            💳	credit card
            🪙	coin
            💹	chart with upwards trend and yen sign
            📈	chart with upwards trend
            📉	chart with downwards trend
            📊	bar chart
            📋	clipboard
            📁	file folder dossier
            📂	open file folder dossier
            🗂️	card index dividers
            🗒️	spiral note pad
            📅	calendar calendrier
            📆	tear-off calendar calendrier
            📇	card index
            🗃️	card file box
            🗄️	file cabinet
            🗑️	wastebasket poubelle
            📌	pushpin
            📍	round pushpin
            ✂️	black scissors
            🖇️	linked paperclips
            📎	paperclip
            ✒️	black nib
            🖊️	lower left ballpoint pen écrire stylo crayon
            🖋️	lower left fountain pen
            ✏️	pencil écrire stylo crayon
            📝	memo écrire stylo crayon
            🔍	left-pointing magnifying glass recherche loupe
            🔎	right-pointing magnifying glass recherche loupe
            🔒	lock clé serrure cadenas
            🔓	open lock clé serrure cadenas
            🔑	key clé serrure cadenas
            🗝️	old key clé serrure cadenas
            🔨	hammer outil réparer
            🪓	axe
            ⚒️	hammer and pick
            🛠️	hammer and wrench outil réparer
            ⛏️	pick
            🪚	carpentry saw
            🔧	wrench outil réparer
            🪛	screwdriver outil réparer
            🔩	nut and bolt
            ⚙️	gear
            🗜️	compression
            ⚖️	scales
            🦯	probing cane
            🔗	link symbol
            ⛓️	chains
            🧲	magnet
            🪜	ladder
            🧪	test tube
            🧫	petri dish
            🧬	dna double helix
            🔭	telescope
            🔬	microscope
            💊	pill
            💉	syringe
            🩺	stethoscope
            🩻	x-ray
            🩹	adhesive bandage
            🩼	crutch
            🚪	door
            🛋️	couch and lamp
            🪑	chair
            🚽	toilet
            🪠	plunger
            🚿	shower
            🛁	bathtub
            🪤	mouse trap
            🧹	broom
            🧺	basket
            🧻	roll of paper
            🧼	bar of soap
            🫧	bubbles
            🪣	bucket
            🧴	lotion bottle
            🧷	safety pin
            🛒	shopping trolley
            🚬	smoking symbol
            ⚰️	coffin mort crâne
            🪦	headstone
            ⚱️	funeral urn
            🏺	amphora
            ⚔️	crossed swords épée
            ⚗️	alembic
            ✉️	envelope lettre courrier message
            🎩	top hat chapeau
            🏷️	label
            👞	mans shoe
            👟	athletic shoe chaussure
            👠	high-heeled shoe chaussure
            👡	womans sandal
            👢	womans boots
            💄	lipstick rouge lèvres
            💣	bomb
            💼	briefcase travail
            💽	minidisc disque
            📀	dvd disque
            📃	page with curl page papier
            📄	page facing up page document
            📏	straight ruler règle
            📐	triangular ruler équerre
            📑	bookmark tabs pages
            📒	ledger cahier
            📓	notebook cahier
            📔	notebook with decorative cover cahier
            📕	closed book livre lire
            📖	open book livre lire
            📗	green book livre lire
            📘	blue book livre
            📙	orange book livre
            📚	books livre lire
            📜	scroll
            📡	satellite antenna antenne
            📤	outbox tray envoyer
            📥	inbox tray recevoir
            📦	package paquet colis carton
            📧	e-mail symbol courrier message
            📨	incoming envelope courrier message
            📩	envelope with downwards arrow above courrier message
            📪	closed mailbox with lowered flag
            📫	closed mailbox with raised flag
            📬	open mailbox with raised flag courrier lettre
            📭	open mailbox with lowered flag
            📮	postbox
            📯	postal horn
            📰	newspaper
            📲	mobile phone with rightwards arrow at left
            📼	videocassette
            📽️	film projector film cinéma
            📿	prayer beads
            🔏	lock with ink pen cadenas
            🔐	closed lock with key cadenas clé
            🔖	bookmark marque page
            🖌️	lower left paintbrush peinture art
            🖍️	lower left crayon
            🗓️	spiral calendar pad calendrier
            🗞️	rolled-up newspaper journal
            🗡️	dagger knife épée
            🗳️	ballot box with ballot vote
            🛍️	shopping bags courses achats
            🛏️	bed lit
            🛗	elevator
            🛡️	shield bouclier
            🥼	lab coat
            🥾	hiking boot
            🥿	flat shoe
            🦺	safety vest
            🦼	motorized wheelchair
            🦽	manual wheelchair
            🧢	billed cap
            🧮	abacus compter
            🧰	toolbox outils boîte
            🧽	sponge éponge
            🧾	receipt facture ticket
            🩴	thong sandal tong
            🪒	razor
            🪞	mirror miroir
            🪟	window fenêtre
            🪥	toothbrush brosse dents
            🪧	placard pancarte
            🪪	identification card
            🪮	hair pick
            """)),
        ("symbols", Read("""
            💯	hundred points symbol cent parfait
            🔔	bell
            🔕	bell with cancellation stroke
            🎵	musical note musique
            🎶	multiple musical notes musique
            ✅	white heavy check mark pouce oui accord bien
            ☑️	ballot box with check
            ❌	cross mark non mauvais
            ❎	negative squared cross mark
            🔱	trident emblem
            📛	name badge
            🔰	japanese symbol for beginner
            ⭕	heavy large circle
            🆚	squared vs
            🆗	squared ok pouce oui accord bien
            🆙	squared up with exclamation mark
            🆒	squared cool
            🆕	squared new
            🆓	squared free
            🔟	keycap ten
            🔠	input symbol for latin capital letters
            🔡	input symbol for latin small letters
            🔢	input symbol for numbers
            🔣	input symbol for symbols
            🔤	input symbol for latin letters
            🅰️	negative squared latin capital letter a
            🅱️	negative squared latin capital letter b
            🆎	negative squared ab
            🅾️	negative squared latin capital letter o
            🆘	squared sos
            ⛔	no entry
            🚫	no entry sign non mauvais
            🚳	no bicycles
            🚭	no smoking symbol
            🚯	do not litter symbol
            🚱	non-potable water symbol
            🚷	no pedestrians
            📵	no mobile phones
            🔞	no one under eighteen symbol
            ☢️	radioactive sign attention danger
            ☣️	biohazard sign attention danger
            ⬆️	upwards black arrow
            ↗️	north east arrow
            ➡️	black rightwards arrow
            ↘️	south east arrow
            ⬇️	downwards black arrow
            ↙️	south west arrow
            ⬅️	leftwards black arrow
            ↖️	north west arrow
            ↕️	up down arrow
            ↔️	left right arrow
            ↩️	leftwards arrow with hook
            ↪️	rightwards arrow with hook
            ⤴️	arrow pointing rightwards then curving upwards
            ⤵️	arrow pointing rightwards then curving downwards
            🔃	clockwise downwards and upwards open circle arrows
            🔄	anticlockwise downwards and upwards open circle arrows
            🔙	back with leftwards arrow above
            🔚	end with leftwards arrow above
            🔛	on with exclamation mark with left right arrow above
            🔜	soon with rightwards arrow above
            🔝	top with upwards arrow above
            🛐	place of worship
            ⚛️	atom symbol
            🕉️	om symbol
            ✡️	star of david
            ☸️	wheel of dharma
            ☯️	yin yang
            ✝️	latin cross
            ☦️	orthodox cross
            🛕	hindu temple
            🕌	mosque
            ⛎	ophiuchus
            ♈	aries
            ♉	taurus
            ♊	gemini
            ♋	cancer
            ♌	leo
            ♍	virgo
            ♎	libra
            ♏	scorpius
            ♐	sagittarius
            ♑	capricorn
            ♒	aquarius
            ♓	pisces
            🆔	squared id
            ⚕️	staff of aesculapius
            ♻️	black universal recycling symbol
            ⚜️	fleur-de-lis
            🏧	automated teller machine
            💲	heavy dollar sign
            ™️	trade mark sign
            ©️	copyright sign
            ®️	registered sign
            〰️	wavy dash
            ➰	curly loop
            ➿	double curly loop
            ✔️	heavy check mark
            ❓	black question mark ornament question
            ❔	white question mark ornament question
            ❕	white exclamation mark ornament
            ❗	heavy exclamation mark symbol
            ‼️	double exclamation mark
            ⁉️	exclamation question mark
            🔅	low brightness symbol
            🔆	high brightness symbol
            🔇	speaker with cancellation stroke
            🔈	speaker
            🔉	speaker with one sound wave
            🔊	speaker with three sound waves
            📢	public address loudspeaker
            📣	cheering megaphone
            💤	sleeping symbol dormir sommeil fatigué
            🕐	clock face one oclock horloge heure temps
            🕑	clock face two oclock
            🕒	clock face three oclock
            🕓	clock face four oclock
            🕔	clock face five oclock
            🕕	clock face six oclock
            🕖	clock face seven oclock
            🕗	clock face eight oclock
            🕘	clock face nine oclock
            🕙	clock face ten oclock
            🕚	clock face eleven oclock
            🕛	clock face twelve oclock
            🕜	clock face one-thirty
            ⚫	medium black circle
            ⚪	medium white circle
            🔴	large red circle
            🔵	large blue circle
            🟤	large brown circle
            🟣	large purple circle
            🟢	large green circle
            🟡	large yellow circle
            🟠	large orange circle
            🔶	large orange diamond
            🔷	large blue diamond
            🔸	small orange diamond
            🔹	small blue diamond
            🔺	up-pointing red triangle
            🔻	down-pointing red triangle
            ♦️	black diamond suit
            🔘	radio button
            🔲	black square button
            🔳	white square button
            ⬛	black large square
            ⬜	white large square
            ◼️	black medium square
            ◻️	white medium square
            ◾	black medium small square
            ◽	white medium small square
            ▪️	black small square
            ▫️	white small square
            🏁	chequered flag drapeau
            🚩	triangular flag on post drapeau
            🎌	crossed flags
            ℹ️	information source information
            ⏏️	eject symbol
            ⏩	black right-pointing double triangle avance
            ⏪	black left-pointing double triangle retour
            ⏫	black up-pointing double triangle
            ⏬	black down-pointing double triangle
            ⏭️	black right-pointing double triangle with vertical bar
            ⏮️	black left-pointing double triangle with vertical bar
            ⏯️	black right-pointing triangle with double vertical bar
            ⏸️	double vertical bar pause
            ⏹️	black square for stop arrêt stop
            ⏺️	black circle for record
            Ⓜ️	circled latin capital letter m
            ▶️	black right-pointing triangle lecture
            ◀️	black left-pointing triangle
            ☪️	star and crescent
            ☮️	peace symbol paix
            ♀️	female sign
            ♂️	male sign
            ♾️	permanent paper sign infini
            ♿	wheelchair symbol handicap
            ⚠️	warning sign attention danger
            ⚧️	male with stroke and male and female sign
            ✖️	heavy multiplication x
            ✳️	eight spoked asterisk
            ✴️	eight pointed black star
            ❇️	sparkle
            ➕	heavy plus sign plus
            ➖	heavy minus sign moins
            ➗	heavy division sign
            〽️	part alternation mark
            ㊗️	circled ideograph congratulation
            ㊙️	circled ideograph secret
            🅿️	negative squared latin capital letter p
            🆑	squared cl
            🆖	squared ng
            🈁	squared katakana koko ici
            🈂️	squared katakana sa
            🈚	squared cjk unified ideograph-7121
            🈯	squared cjk unified ideograph-6307
            🈲	squared cjk unified ideograph-7981
            🈳	squared cjk unified ideograph-7a7a
            🈴	squared cjk unified ideograph-5408
            🈵	squared cjk unified ideograph-6e80
            🈶	squared cjk unified ideograph-6709
            🈷️	squared cjk unified ideograph-6708
            🈸	squared cjk unified ideograph-7533
            🈹	squared cjk unified ideograph-5272
            🈺	squared cjk unified ideograph-55b6
            🉐	circled ideograph advantage
            🉑	circled ideograph accept
            🎦	cinema
            💠	diamond shape with a dot inside losange
            💮	white flower
            💱	currency exchange
            📳	vibration mode
            📴	mobile phone off
            📶	antenna with bars réseau signal
            🔀	twisted rightwards arrows
            🔁	clockwise rightwards and leftwards open circle arrows répéter
            🔂	clockwise rightwards and leftwards open circle arrows with circled one overlay répéter
            🔯	six pointed star with middle dot
            🔼	up-pointing small red triangle
            🔽	down-pointing small red triangle
            🕎	menorah with nine branches
            🕝	clock face two-thirty
            🕞	clock face three-thirty
            🕟	clock face four-thirty
            🕠	clock face five-thirty
            🕡	clock face six-thirty
            🕢	clock face seven-thirty
            🕣	clock face eight-thirty
            🕤	clock face nine-thirty
            🕥	clock face ten-thirty
            🕦	clock face eleven-thirty
            🕧	clock face twelve-thirty
            🚮	put litter in its place symbol poubelle
            🚰	potable water symbol eau robinet
            🚸	children crossing
            🚹	mens symbol homme
            🚺	womens symbol femme
            🚻	restroom toilettes
            🚼	baby symbol bébé
            🚾	water closet toilettes
            🛂	passport control
            🛃	customs
            🛄	baggage claim
            🛅	left luggage
            🛜	wireless wifi réseau
            🟥	large red square
            🟦	large blue square
            🟧	large orange square
            🟨	large yellow square
            🟩	large green square
            🟪	large purple square
            🟫	large brown square
            🟰	heavy equals sign
            🪯	khanda
            """)),
        ("flags", Read("""
            🏳️	waving white flag drapeau
            🏴	waving black flag drapeau
            🏴‍☠️	waving black flag skull and crossbones
            🏳️‍🌈	waving white flag rainbow drapeau
            🏳️‍⚧️	waving white flag male with stroke and male and female sign
            🇺🇳	flag un
            🇦🇨	flag ac
            🇦🇩	flag ad
            🇦🇪	flag ae
            🇦🇫	flag af
            🇦🇬	flag ag
            🇦🇮	flag ai
            🇦🇱	flag al
            🇦🇲	flag am
            🇦🇴	flag ao
            🇦🇶	flag aq
            🇦🇷	flag ar
            🇦🇸	flag as
            🇦🇹	flag at
            🇦🇺	flag au
            🇦🇼	flag aw
            🇦🇽	flag ax
            🇦🇿	flag az
            🇧🇦	flag ba
            🇧🇧	flag bb
            🇧🇩	flag bd
            🇧🇪	flag be belgique
            🇧🇫	flag bf
            🇧🇬	flag bg
            🇧🇭	flag bh
            🇧🇮	flag bi
            🇧🇯	flag bj
            🇧🇱	flag bl
            🇧🇲	flag bm
            🇧🇳	flag bn
            🇧🇴	flag bo
            🇧🇶	flag bq
            🇧🇷	flag br
            🇧🇸	flag bs
            🇧🇹	flag bt
            🇧🇻	flag bv
            🇧🇼	flag bw
            🇧🇾	flag by
            🇧🇿	flag bz
            🇨🇦	flag ca canada
            🇨🇨	flag cc
            🇨🇩	flag cd
            🇨🇫	flag cf
            🇨🇬	flag cg
            🇨🇭	flag ch suisse
            🇨🇮	flag ci
            🇨🇰	flag ck
            🇨🇱	flag cl
            🇨🇲	flag cm
            🇨🇳	flag cn chine
            🇨🇴	flag co
            🇨🇵	flag cp
            🇨🇷	flag cr
            🇨🇺	flag cu
            🇨🇻	flag cv
            🇨🇼	flag cw
            🇨🇽	flag cx
            🇨🇾	flag cy
            🇨🇿	flag cz
            🇩🇪	flag de allemagne
            🇩🇬	flag dg
            🇩🇯	flag dj
            🇩🇰	flag dk
            🇩🇲	flag dm
            🇩🇴	flag do
            🇩🇿	flag dz
            🇪🇦	flag ea
            🇪🇨	flag ec
            🇪🇪	flag ee
            🇪🇬	flag eg
            🇪🇭	flag eh
            🇪🇷	flag er
            🇪🇸	flag es espagne
            🇪🇹	flag et
            🇪🇺	flag eu europe
            🇫🇮	flag fi
            🇫🇯	flag fj
            🇫🇰	flag fk
            🇫🇲	flag fm
            🇫🇴	flag fo
            🇫🇷	flag fr france français
            🇬🇦	flag ga
            🇬🇧	flag gb angleterre royaume-uni
            🇬🇩	flag gd
            🇬🇪	flag ge
            🇬🇫	flag gf
            🇬🇬	flag gg
            🇬🇭	flag gh
            🇬🇮	flag gi
            🇬🇱	flag gl
            🇬🇲	flag gm
            🇬🇳	flag gn
            🇬🇵	flag gp
            🇬🇶	flag gq
            🇬🇷	flag gr
            🇬🇸	flag gs
            🇬🇹	flag gt
            🇬🇺	flag gu
            🇬🇼	flag gw
            🇬🇾	flag gy
            🇭🇰	flag hk
            🇭🇲	flag hm
            🇭🇳	flag hn
            🇭🇷	flag hr
            🇭🇹	flag ht
            🇭🇺	flag hu
            🇮🇨	flag ic
            🇮🇩	flag id
            🇮🇪	flag ie
            🇮🇱	flag il
            🇮🇲	flag im
            🇮🇳	flag in
            🇮🇴	flag io
            🇮🇶	flag iq
            🇮🇷	flag ir
            🇮🇸	flag is
            🇮🇹	flag it italie
            🇯🇪	flag je
            🇯🇲	flag jm
            🇯🇴	flag jo
            🇯🇵	flag jp japon
            🇰🇪	flag ke
            🇰🇬	flag kg
            🇰🇭	flag kh
            🇰🇮	flag ki
            🇰🇲	flag km
            🇰🇳	flag kn
            🇰🇵	flag kp
            🇰🇷	flag kr
            🇰🇼	flag kw
            🇰🇾	flag ky
            🇰🇿	flag kz
            🇱🇦	flag la
            🇱🇧	flag lb
            🇱🇨	flag lc
            🇱🇮	flag li
            🇱🇰	flag lk
            🇱🇷	flag lr
            🇱🇸	flag ls
            🇱🇹	flag lt
            🇱🇺	flag lu
            🇱🇻	flag lv
            🇱🇾	flag ly
            🇲🇦	flag ma
            🇲🇨	flag mc
            🇲🇩	flag md
            🇲🇪	flag me
            🇲🇫	flag mf
            🇲🇬	flag mg
            🇲🇭	flag mh
            🇲🇰	flag mk
            🇲🇱	flag ml
            🇲🇲	flag mm
            🇲🇳	flag mn
            🇲🇴	flag mo
            🇲🇵	flag mp
            🇲🇶	flag mq
            🇲🇷	flag mr
            🇲🇸	flag ms
            🇲🇹	flag mt
            🇲🇺	flag mu
            🇲🇻	flag mv
            🇲🇼	flag mw
            🇲🇽	flag mx
            🇲🇾	flag my
            🇲🇿	flag mz
            🇳🇦	flag na
            🇳🇨	flag nc
            🇳🇪	flag ne
            🇳🇫	flag nf
            🇳🇬	flag ng
            🇳🇮	flag ni
            🇳🇱	flag nl
            🇳🇴	flag no
            🇳🇵	flag np
            🇳🇷	flag nr
            🇳🇺	flag nu
            🇳🇿	flag nz
            🇴🇲	flag om
            🇵🇦	flag pa
            🇵🇪	flag pe
            🇵🇫	flag pf
            🇵🇬	flag pg
            🇵🇭	flag ph
            🇵🇰	flag pk
            🇵🇱	flag pl
            🇵🇲	flag pm
            🇵🇳	flag pn
            🇵🇷	flag pr
            🇵🇸	flag ps
            🇵🇹	flag pt portugal
            🇵🇼	flag pw
            🇵🇾	flag py
            🇶🇦	flag qa
            🇷🇪	flag re
            🇷🇴	flag ro
            🇷🇸	flag rs
            🇷🇺	flag ru
            🇷🇼	flag rw
            🇸🇦	flag sa
            🇸🇧	flag sb
            🇸🇨	flag sc
            🇸🇩	flag sd
            🇸🇪	flag se
            🇸🇬	flag sg
            🇸🇭	flag sh
            🇸🇮	flag si
            🇸🇯	flag sj
            🇸🇰	flag sk
            🇸🇱	flag sl
            🇸🇲	flag sm
            🇸🇳	flag sn
            🇸🇴	flag so
            🇸🇷	flag sr
            🇸🇸	flag ss
            🇸🇹	flag st
            🇸🇻	flag sv
            🇸🇽	flag sx
            🇸🇾	flag sy
            🇸🇿	flag sz
            🇹🇦	flag ta
            🇹🇨	flag tc
            🇹🇩	flag td
            🇹🇫	flag tf
            🇹🇬	flag tg
            🇹🇭	flag th
            🇹🇯	flag tj
            🇹🇰	flag tk
            🇹🇱	flag tl
            🇹🇲	flag tm
            🇹🇳	flag tn
            🇹🇴	flag to
            🇹🇷	flag tr
            🇹🇹	flag tt
            🇹🇻	flag tv
            🇹🇼	flag tw
            🇹🇿	flag tz
            🇺🇦	flag ua
            🇺🇬	flag ug
            🇺🇲	flag um
            🇺🇸	flag us états-unis amérique
            🇺🇾	flag uy
            🇺🇿	flag uz
            🇻🇦	flag va
            🇻🇨	flag vc
            🇻🇪	flag ve
            🇻🇬	flag vg
            🇻🇮	flag vi
            🇻🇳	flag vn
            🇻🇺	flag vu
            🇼🇫	flag wf
            🇼🇸	flag ws
            🇽🇰	flag xk
            🇾🇪	flag ye
            🇾🇹	flag yt
            🇿🇦	flag za
            🇿🇲	flag zm
            🇿🇼	flag zw
            🏴󠁧󠁢󠁥󠁮󠁧󠁿	waving black flag tag latin small letter g tag latin small letter b tag latin small letter e tag latin small letter n tag latin small letter g cancel tag
            🏴󠁧󠁢󠁳󠁣󠁴󠁿	waving black flag tag latin small letter g tag latin small letter b tag latin small letter s tag latin small letter c tag latin small letter t cancel tag
            🏴󠁧󠁢󠁷󠁬󠁳󠁿	waving black flag tag latin small letter g tag latin small letter b tag latin small letter w tag latin small letter l tag latin small letter s cancel tag
            """)),
    ];

    private static Emoji[] Read(string lines) => [.. lines.Split('\n').Select(line => line.TrimEnd('\r').Split('\t')).Where(parts => parts.Length == 2).Select(parts => new Emoji(parts[0], parts[1]))];

    /// <summary>With the words by which it is known, when it is.</summary>
    public static Emoji Of(string text) => Kinds.SelectMany(kind => kind.All).FirstOrDefault(emoji => emoji.Text == text) ?? new(text, text);

    /// <summary>Those that answer to all the words, or to their beginning.</summary>
    public static IReadOnlyList<Emoji> Find(string text)
    {
        var wanted = Plain(text).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return wanted.Length == 0 ? [] : [.. Kinds.SelectMany(kind => kind.All).Where(emoji => Plain(emoji.Words).Split(' ') is var words && wanted.All(part => words.Any(word => word.StartsWith(part, StringComparison.Ordinal)))).DistinctBy(emoji => emoji.Text)];
    }

    /// <summary>Without accents nor capitals: "etoile" finds "étoile".</summary>
    private static string Plain(string text) => string.Concat(text.Normalize(System.Text.NormalizationForm.FormD).Where(letter => char.GetUnicodeCategory(letter) != System.Globalization.UnicodeCategory.NonSpacingMark)).ToUpperInvariant().Replace("Œ", "OE", StringComparison.Ordinal).Replace('-', ' ');
}
