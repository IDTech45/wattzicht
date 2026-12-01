/**
 * Installateurs die met Wattzicht werken, zoals getoond op de website.
 *
 * Leeg tot er een installateur is die er echt mee akkoord is. Hier stond Triple Energie met hun
 * naam, hun plaats en hun logo van hun eigen site, terwijl er niets getekend was. Een bedrijf dat
 * jouw site opent en zichzelf als partner ziet staan is een gesprek dat je niet wilt voeren, en
 * voor een bezoeker is het een referentie die er niet is.
 *
 * Staat deze lijst leeg, dan verdwijnt het blok op de installateurspagina vanzelf.
 */
export interface Partner {
  name: string
  city: string
  logo: string
  url: string
}

export const partners: Partner[] = []
